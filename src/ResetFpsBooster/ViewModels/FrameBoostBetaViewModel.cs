using System.Windows.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using ResetFpsBooster.Core.Models;
using ResetFpsBooster.Services;
using ResetFpsBooster.Core.Localization;

namespace ResetFpsBooster.ViewModels;

public sealed partial class FrameBoostBetaViewModel : ViewModelBase, IDisposable
{
    private readonly IFrameBoostBetaService _service;
    private DispatcherTimer? _telemetryTimer;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanSaveForGame))]
    private bool _isRunning;
    [ObservableProperty] private string? _statusMessage;
    [ObservableProperty] private FrameBoostBetaTelemetry _telemetry = new();

    /// Picked BEFORE starting, because the engine reads it once at launch.
    /// Changing it while FrameBoost runs does nothing until the next start,
    /// which is why the toggle is disabled while it is running rather than
    /// silently ignored.
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CapAdvice))]
    private bool _lowLatency;

    /// The mode: Auto (0) or a fixed 2x to 10x, i.e. one to nine generated
    /// frames per real frame. Picked before starting, like low latency, which
    /// keeps the engine at 2x.
    public IReadOnlyList<FactorChoice> Factors { get; } = BuildFactors();

    private static IReadOnlyList<FactorChoice> BuildFactors()
    {
        // Modes above the plan stay in the list, marked: seeing what Ultimate
        // adds is part of the offer. Starting one says why it does not run.
        var list = new List<FactorChoice> { new(0, Loc.T("FB.FactorAuto") + " · Ultimate") };
        list.Add(new FactorChoice(2, "2x"));
        // 3x to 5x carry the mark too: premium bought before ultimate keeps
        // them (PlanStatus.Legacy) and can still start them despite the label.
        for (int f = 3; f <= 10; f++) list.Add(new FactorChoice(f, $"{f}x · Ultimate"));
        return list;
    }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CapAdvice))]
    [NotifyPropertyChangedFor(nameof(IsAuto))]
    [NotifyPropertyChangedFor(nameof(ModeLockNotice))]
    private int _factor;

    partial void OnFactorChanged(int value)
    {
        _settings.Current.FrameBoostFactor = value;
        _settings.Save();
    }

    /// AUTO: the frames a second the screen should get. The engine picks the
    /// factor from the game's measured frame rate and follows it.
    public bool IsAuto => Factor == 0;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CapAdvice))]
    private int _autoTargetFps;

    partial void OnAutoTargetFpsChanged(int value)
    {
        _settings.Current.FrameBoostAutoFps = value;
        _settings.Save();
    }

    /// The factor the engine will really run: low latency stays at 2x.
    private int EffectiveFactor => LowLatency ? 2 : Math.Max(Factor, 2);

    /// THE CAP TO RECOMMEND, from the refresh rate the user picks.
    ///
    /// FrameBoost doubles the game's frame rate, so the game should run at no
    /// more than half the refresh rate for the doubled output to fit the panel:
    /// 72 on 144 Hz, 60 on 120 Hz. It is also a GPU budget: generating one
    /// frame costs several milliseconds at 1440p and peaks near 10 ms under
    /// fast motion, and a game already holding the GPU at 100% leaves none.
    ///
    /// Picked from a list rather than read from Windows. Reading the primary
    /// display was wrong for anyone playing on the other of two monitors, and
    /// a recommendation built on the wrong number is worse than none.
    private readonly ISettingsService _settings;

    public IReadOnlyList<int> RefreshRates { get; } =
        new[] { 60, 75, 100, 120, 144, 165, 170, 180, 200, 240, 280, 360 };

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CapAdvice))]
    private int _displayHz;

    partial void OnDisplayHzChanged(int value)
    {
        _settings.Current.FrameBoostDisplayHz = value;
        _settings.Save();
    }

    public string CapAdvice => IsAuto && !LowLatency
        ? Loc.F("FB.CapAdviceAuto", AutoTargetFps)
        : Loc.F("FB.CapAdvice", DisplayHz / EffectiveFactor, DisplayHz, EffectiveFactor);

    /// THE GAME WINDOW, picked from a list like the refresh rate.
    ///
    /// The first entry is "automatic": the engine's five-second countdown,
    /// for anyone who would rather switch to the game than find it here.
    /// Everything else is a real window, passed to the engine by handle, so
    /// the one that is captured is the one that was chosen.
    public System.Collections.ObjectModel.ObservableCollection<GameWindowChoice> GameWindows { get; } = new();

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanSaveForGame))]
    private GameWindowChoice? _selectedGameWindow;

    partial void OnSelectedGameWindowChanged(GameWindowChoice? value)
    {
        if (value is null || value.Handle == 0) return;
        _settings.Current.FrameBoostLastProcess = value.ProcessName;
        _settings.Save();
    }

    [RelayCommand]
    private void RefreshGameWindows()
    {
        var keep = SelectedGameWindow;
        GameWindows.Clear();
        GameWindows.Add(new GameWindowChoice(0, Loc.T("FB.WindowAuto"), ""));
        foreach (var w in FrameBoostBetaWindowList.Read()) GameWindows.Add(w);

        // Same window if it is still open, else the same game as last time,
        // else automatic.
        SelectedGameWindow =
            GameWindows.FirstOrDefault(w => keep is not null && w.Handle == keep.Handle && w.Handle != 0)
            ?? GameWindows.FirstOrDefault(w => w.Handle != 0 && string.Equals(w.ProcessName,
                   _settings.Current.FrameBoostLastProcess, StringComparison.OrdinalIgnoreCase))
            ?? GameWindows[0];
    }

    /// What the engine is doing right now, in the user.s terms. Three states
    /// read as "Native FPS: 0" on their own and mean completely different
    /// things: a still picture, a source that is too fast to double, and a
    /// capture that has stopped delivering. Only the last one is a fault.
    private int _noticeHoldTicks;
    private string? _shownNotice;

    /// The notice only appears after the condition has held for about a second,
    /// and disappears the same way. Without that it flickered on every second
    /// that happened to contain no new frames - a pause between rounds, a
    /// loading screen, a moment of standing still - which reads as a fault
    /// light blinking rather than as information.
    public string? StatusNotice
    {
        get
        {
            string? live = LiveNotice;
            if (live == _shownNotice) { _noticeHoldTicks = 0; return _shownNotice; }
            if (++_noticeHoldTicks < 3) return _shownNotice;
            _noticeHoldTicks = 0;
            _shownNotice = live;
            return _shownNotice;
        }
    }

    private string? LiveNotice
    {
        get
        {
            if (!IsRunning) return null;

            // Only one reason is worth interrupting for: the game needs the whole
            // graphics card, so generating would cost it frames. The other case -
            // a source too fast to double on this display - is no longer reported,
            // and no longer switched on and off, because a source hovering near
            // that threshold produced a notice that came and went constantly.
            if (Telemetry.NoGpuRoom is 1 && Telemetry.SourceFps is > 1)
                return Loc.T("FB.Notice.NoGpu");

            bool noNewContent = (Telemetry.SourceFps ?? Telemetry.NativeFps) is null or < 1;
            if (!noNewContent) return null;

            // Frames still arrive, they are just identical - the game is
            // running, the picture is standing still. Nothing to double, and
            // nothing wrong.
            if (Telemetry.DuplicateFps is > 5)
                return Loc.T("FB.Notice.Still");

            return Loc.T("FB.Notice.NoFrames");
        }
    }

    /// FRAMEBOOST IS PREMIUM, and the answer comes from the server.
    ///
    /// IsPremium starts false and is filled in by asking Supabase, never read
    /// from anything local the user could edit. It is asked again whenever the
    /// sign-in state changes - the stored session is restored in the background
    /// at start-up, so a premium user who opens this page in the first second
    /// sees it unlock a moment later rather than stay locked.
    ///
    /// What this does NOT protect against, stated so nobody mistakes it for
    /// more: a check inside a desktop app can be patched out, and the engine
    /// executable can be started by hand. It keeps honest users honest. Real
    /// enforcement would need the engine itself to verify a signed token.
    private readonly IAuthService _auth;
    private readonly Action _openAccount;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsLocked))]
    private bool _isPremium;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsLocked))]
    private bool _premiumChecked;

    /// Locked only once the server has answered no. While the question is
    /// still out, neither the lock nor the buttons are shown - a paying user
    /// should not see a lock flash up for a second.
    public bool IsLocked => PremiumChecked && !IsPremium;
    public bool IsSignedIn => _auth.IsSignedIn;

    public FrameBoostBetaViewModel(IFrameBoostBetaService service, ISettingsService settings,
                                   IAuthService auth, FrameBoostAutoStarter autoStart, Action openAccount)
    {
        _service = service;
        _settings = settings;
        _auth = auth;
        _autoStart = autoStart;
        _openAccount = openAccount;
        RefreshGameProfiles();
        // Started by the per-game watcher, or still running from before the
        // page was opened: show it as running and follow it.
        _autoStart.Started += (_, _) => FollowRunning();
        if (_service.FrameBoostOn) FollowRunning();
        _auth.SignInStateChanged += (_, _) =>
        {
            OnPropertyChanged(nameof(IsSignedIn));
            _ = CheckPremiumAsync();
        };
        _ = CheckPremiumAsync();
        _displayHz = settings.Current.FrameBoostDisplayHz > 0 ? settings.Current.FrameBoostDisplayHz : 144;
        var savedFactor = settings.Current.FrameBoostFactor;
        _factor = savedFactor == 0 ? 0 : Math.Clamp(savedFactor, 2, 10);
        _autoTargetFps = settings.Current.FrameBoostAutoFps > 0 ? settings.Current.FrameBoostAutoFps : _displayHz;

        // Built in code from a format string, so it has to be re-announced
        // when the language changes; the XAML texts follow on their own.
        Loc.LanguageChanged += (_, _) =>
        {
            OnPropertyChanged(nameof(CapAdvice));
            RefreshGameWindows();   // relabels the "automatic" entry
        };
        RefreshGameWindows();
    }

    private readonly FrameBoostAutoStarter _autoStart;

    // ---- LIVE DISPLAY IN GAME (Ultimate) -----------------------------------

    /// The corner label while FrameBoost runs (FrameBoostLiveOverlay); the
    /// service reads this setting every half second, so it applies at once.
    public bool LiveOverlay
    {
        get => _settings.Current.FrameBoostLiveOverlay;
        set
        {
            if (_settings.Current.FrameBoostLiveOverlay == value) return;
            _settings.Current.FrameBoostLiveOverlay = value;
            _settings.Save();
            OnPropertyChanged();
        }
    }

    // ---- FRAMEBOOST PER GAME (Ultimate) ------------------------------------

    /// The saved games, for the list on the page.
    public System.Collections.ObjectModel.ObservableCollection<GameProfileRow> GameProfiles { get; } = new();
    public bool HasGameProfiles => GameProfiles.Count > 0;

    /// Saving needs a real game window picked (not the countdown) and Ultimate.
    public bool CanSaveForGame => SelectedGameWindow is { Handle: not 0 } && !IsRunning;

    private void RefreshGameProfiles()
    {
        GameProfiles.Clear();
        foreach (var (exe, p) in _settings.Current.FrameBoostGameProfiles.OrderBy(kv => kv.Value.DisplayName))
            GameProfiles.Add(new GameProfileRow(exe, p, this));
        OnPropertyChanged(nameof(HasGameProfiles));
    }

    [RelayCommand]
    private async Task SaveForGameAsync()
    {
        if (SelectedGameWindow is not { Handle: not 0 } game) return;
        await CheckPremiumAsync();
        if (!Plan.IsUltimate) { StatusMessage = Loc.T("FB.PerGameNeedsUltimate"); return; }
        _settings.Current.FrameBoostGameProfiles[game.ProcessName.ToLowerInvariant()] = new FrameBoostGameProfile
        {
            DisplayName = game.Title,
            Factor = Factor,
            AutoFps = AutoTargetFps,
            LowLatency = LowLatency,
            AutoStart = true,
        };
        _settings.Save();
        _autoStart.RefreshPlan();
        RefreshGameProfiles();
        StatusMessage = Loc.F("FB.PerGameSaved", game.Title);
    }

    internal void RemoveGameProfile(string exe)
    {
        _settings.Current.FrameBoostGameProfiles.Remove(exe);
        _settings.Save();
        RefreshGameProfiles();
    }

    internal void SetGameAutoStart(string exe, bool on)
    {
        if (!_settings.Current.FrameBoostGameProfiles.TryGetValue(exe, out var p)) return;
        p.AutoStart = on;
        _settings.Save();
    }

    public sealed partial class GameProfileRow : ObservableObject
    {
        private readonly string _exe;
        private readonly FrameBoostBetaViewModel _owner;

        public GameProfileRow(string exe, FrameBoostGameProfile p, FrameBoostBetaViewModel owner)
        {
            _exe = exe;
            _owner = owner;
            Name = string.IsNullOrWhiteSpace(p.DisplayName) ? exe : p.DisplayName;
            Mode = (p.Factor == 0 ? Loc.T("FB.FactorAuto") + " " + p.AutoFps + " FPS" : p.Factor + "x")
                   + (p.LowLatency ? " · " + Loc.T("FB.LowLatency") : "");
            _autoStart = p.AutoStart;
        }

        public string Name { get; }
        public string Exe => _exe;
        public string Mode { get; }

        [ObservableProperty] private bool _autoStart;
        partial void OnAutoStartChanged(bool value) => _owner.SetGameAutoStart(_exe, value);

        [RelayCommand] private void Remove() => _owner.RemoveGameProfile(_exe);
    }

    // Shows a run the page did not start itself (the watcher, or one left on
    // from before) and polls it like its own.
    private void FollowRunning()
    {
        if (IsRunning || !_service.FrameBoostOn) return;
        IsRunning = true;
        StatusMessage = _autoStart.ActiveGame is { } g ? Loc.F("FB.PerGameStarted", g) : null;
        StartTelemetry();
    }

    private async Task CheckPremiumAsync()
    {
        Plan = await _auth.PlanStatusAsync();
        IsPremium = Plan.IsPremium;
        PremiumChecked = true;
        OnPropertyChanged(nameof(ModeLockNotice));
    }

    /// The paid tier, asked from the server with premium (see CheckPremiumAsync).
    public PlanStatus Plan { get; private set; } = PlanStatus.Free;

    /// Whether the picked mode is in the plan: Auto and 6x to 10x are
    /// ultimate, 3x to 5x ultimate or premium bought before ultimate existed.
    private bool ModeAllowed => Factor == 0 ? Plan.AllowsAuto : Factor <= Plan.MaxFactor;

    /// Shown under the mode box when the picked mode needs ultimate.
    public string? ModeLockNotice => PremiumChecked && IsPremium && !ModeAllowed ? Loc.T("FB.NeedsUltimate") : null;

    [RelayCommand]
    private void OpenAccount() => _openAccount();

    [RelayCommand]
    public async Task StartCapture()
    {
        // Asked again at the moment it matters, not trusted from when the page
        // opened: premium can lapse, or be revoked, while the page sits open.
        await CheckPremiumAsync();
        if (!IsPremium)
        {
            StatusMessage = Loc.T("FB.PremiumFeatureDot");
            return;
        }
        if (!ModeAllowed)
        {
            StatusMessage = Loc.T("FB.NeedsUltimate");
            return;
        }

        // A game restarted since the list was read has a new window; the old
        // handle would make the engine exit. Read the list again first.
        if (SelectedGameWindow is { Handle: not 0 } picked && !FrameBoostBetaWindowList.StillExists(picked.Handle))
        {
            RefreshGameWindows();
            if (SelectedGameWindow is null || SelectedGameWindow.Handle == 0)
            {
                StatusMessage = Loc.T("FB.WindowGone");
                return;
            }
        }

        var error = _service.StartFrameBoost(LowLatency, Factor, AutoTargetFps, SelectedGameWindow?.Handle ?? 0, DisplayHz);
        if (error is not null)
        {
            StatusMessage = error;
            IsRunning = false;
            return;
        }

        StatusMessage = null;
        IsRunning = true;
        StartTelemetry();
    }

    private void StartTelemetry()
    {
        _telemetryTimer?.Stop();
        _telemetryTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(500) };
        _telemetryTimer.Tick += (_, _) =>
        {
            Telemetry = _service.ReadLatestTelemetry();
            OnPropertyChanged(nameof(StatusNotice));
            if (!_service.FrameBoostOn)
            {
                // The native engine exited on its own (failsafe path or a
                // genuine failure) - reflect that honestly instead of
                // pretending it's still running.
                EndRun();
                StatusMessage = Loc.T("FB.Stopped") + (_service.LastExitReason is { } why ? " (" + why + ")" : "");
            }
        };
        _telemetryTimer.Start();
    }

    /// The stop button. Also tells the per-game watcher not to start again on
    /// this window - it must never fight the user.
    [RelayCommand]
    public void StopCapture()
    {
        _autoStart.NoteUserStopped();
        EndRun();
    }

    private void EndRun()
    {
        _telemetryTimer?.Stop();
        _telemetryTimer = null;
        _service.StopFrameBoost();
        IsRunning = false;
        Telemetry = new FrameBoostBetaTelemetry();
    }

    public void Dispose() => EndRun();
}

/// One entry of the mode list: 0 = Auto, otherwise the fixed factor.
public sealed record FactorChoice(int Value, string Label);
