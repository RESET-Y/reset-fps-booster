using System.Runtime.InteropServices;
using System.Windows.Threading;
using ResetFpsBooster.Core.Models;

namespace ResetFpsBooster.Services;

/// <summary>
/// FRAMEBOOST PER GAME, AUTOSTART (Ultimate, 2026-12-19).
///
/// Every two seconds: when FrameBoost is off and the window in front belongs
/// to a game saved with autostart, FrameBoost starts on that window with the
/// game's saved mode. The engine stops by itself when the game's window goes,
/// and the watcher starts it again the next time the game is in front.
///
/// Only the window in front counts, and it has to stay in front for two checks
/// in a row: a game's launcher or a second window of the same program that
/// pops up for a moment is not the game. A window the user stopped FrameBoost
/// on by hand is left alone until it closes - autostart must never fight the
/// stop button.
///
/// Nothing is read from the game: only its window handle, its title and the
/// name of its program, the same as the window list on the FrameBoost page.
/// </summary>
public sealed class FrameBoostAutoStarter : IDisposable
{
    private readonly IFrameBoostBetaService _frameBoost;
    private readonly ISettingsService _settings;
    private readonly IAuthService _auth;
    private readonly DispatcherTimer _timer;

    private long _candidate;            // window seen in front last check
    private long _startedOn;            // window the watcher started FrameBoost on
    private long _userStoppedOn;        // window the user stopped it on: hands off
    private PlanStatus _plan = PlanStatus.Free;
    private DateTime _planCheckedAt = DateTime.MinValue;
    private bool _checkingPlan;

    public FrameBoostAutoStarter(IFrameBoostBetaService frameBoost, ISettingsService settings, IAuthService auth)
    {
        _frameBoost = frameBoost;
        _settings = settings;
        _auth = auth;
        _timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
        _timer.Tick += (_, _) => Tick();
    }

    /// <summary>The game it started FrameBoost for, or null. For the page.</summary>
    public string? ActiveGame { get; private set; }

    /// <summary>Raised when the watcher started FrameBoost, so an open page can follow.</summary>
    public event EventHandler? Started;

    public void Start() => _timer.Start();

    public void Dispose() => _timer.Stop();

    /// <summary>The page's stop button: do not start again on this window.</summary>
    public void NoteUserStopped()
    {
        if (_startedOn != 0) _userStoppedOn = _startedOn;
        _startedOn = 0;
        ActiveGame = null;
    }

    /// <summary>After a purchase or sign-in the plan is asked again at the next check.</summary>
    public void RefreshPlan() => _planCheckedAt = DateTime.MinValue;

    private void Tick()
    {
        var profiles = _settings.Current.FrameBoostGameProfiles;
        if (profiles.Count == 0 || !profiles.Values.Any(p => p.AutoStart)) return;

        if (_frameBoost.FrameBoostOn)
        {
            _candidate = 0;
            return;
        }
        if (_startedOn != 0)
        {
            // It was on for a game and stopped by itself: the game closed or
            // its window went. Ready for the next time.
            _startedOn = 0;
            ActiveGame = null;
        }
        if (_userStoppedOn != 0 && !FrameBoostBetaWindowList.StillExists(_userStoppedOn)) _userStoppedOn = 0;

        _ = RefreshPlanIfStaleAsync();
        if (!_plan.IsUltimate) return;

        var front = GetForegroundWindow().ToInt64();
        if (front == 0 || front == _userStoppedOn) { _candidate = 0; return; }

        var window = FrameBoostBetaWindowList.Read().FirstOrDefault(w => w.Handle == front);
        if (window is null
            || !profiles.TryGetValue(window.ProcessName.ToLowerInvariant(), out var profile)
            || !profile.AutoStart)
        {
            _candidate = 0;
            return;
        }

        // Two checks in a row in front before anything starts.
        if (_candidate != front) { _candidate = front; return; }
        _candidate = 0;

        var s = _settings.Current;
        int hz = s.FrameBoostDisplayHz > 0 ? s.FrameBoostDisplayHz : 144;
        int autoFps = profile.AutoFps > 0 ? profile.AutoFps : hz;
        var error = _frameBoost.StartFrameBoost(profile.LowLatency, profile.Factor, autoFps, front, hz);
        if (error is not null) return;

        _startedOn = front;
        ActiveGame = string.IsNullOrWhiteSpace(profile.DisplayName) ? window.Title : profile.DisplayName;
        Started?.Invoke(this, EventArgs.Empty);
    }

    // The plan comes from the server; asked at most every five minutes, so a
    // two-second timer does not turn into a stream of requests.
    private async Task RefreshPlanIfStaleAsync()
    {
        if (_checkingPlan || DateTime.UtcNow - _planCheckedAt < TimeSpan.FromMinutes(5)) return;
        _checkingPlan = true;
        try
        {
            _plan = await _auth.PlanStatusAsync();
            _planCheckedAt = DateTime.UtcNow;
        }
        catch { /* stays as it was; asked again next time */ }
        finally { _checkingPlan = false; }
    }

    [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
}
