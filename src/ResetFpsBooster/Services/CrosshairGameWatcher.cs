using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows.Threading;
using ResetFpsBooster.Core.Models;

namespace ResetFpsBooster.Services;

/// <summary>
/// CROSSHAIR PER GAME (Ultimate, 2026-12-20).
///
/// Once a second it looks at the window in front. When that window's program
/// has a crosshair of its own (saved on the Crosshair page), that crosshair is
/// shown - whether or not the crosshair is switched on in general. When the
/// player leaves that game, the usual crosshair comes back if it is switched
/// on, or the overlay goes away. With "only in saved games" the usual
/// crosshair is also hidden while no saved game is in front.
///
/// Nothing is read from the game: only which program owns the window in
/// front. The crosshair stays the same click-through overlay as always.
/// </summary>
public sealed class CrosshairGameWatcher : IDisposable
{
    private readonly ICrosshairService _crosshair;
    private readonly ISettingsService _settings;
    private readonly IAuthService _auth;
    private readonly DispatcherTimer _timer;

    private PlanStatus _plan = PlanStatus.Free;
    private DateTime _planCheckedAt = DateTime.MinValue;
    private bool _checkingPlan;
    private readonly uint _ownPid = (uint)Environment.ProcessId;

    public CrosshairGameWatcher(ICrosshairService crosshair, ISettingsService settings, IAuthService auth)
    {
        _crosshair = crosshair;
        _settings = settings;
        _auth = auth;
        _timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        _timer.Tick += (_, _) => Tick();
    }

    /// <summary>The game whose own crosshair is on screen, or null.</summary>
    public string? ActiveGame { get; private set; }

    public void Start() => _timer.Start();
    public void Dispose() => _timer.Stop();

    /// <summary>After a change on the page: apply at the next tick, and ask the plan again.</summary>
    public void Refresh()
    {
        ActiveGame = null;
        _planCheckedAt = DateTime.MinValue;
    }

    private void Tick()
    {
        var s = _settings.Current;
        if (s.CrosshairGameProfiles.Count == 0 && !s.CrosshairOnlyInSavedGames)
        {
            ActiveGame = null;
            return;
        }
        _ = RefreshPlanIfStaleAsync();
        if (!_plan.IsUltimate) return;

        var exe = ForegroundProcess(out var isOwnWindow);
        // The app itself in front (the player is editing the crosshair): leave
        // whatever is shown as it is, so the page's preview and toggle work.
        if (isOwnWindow) return;

        if (exe is not null && s.CrosshairGameProfiles.TryGetValue(exe, out var own))
        {
            if (ActiveGame != exe || !_crosshair.IsShown)
            {
                if (_crosshair.Show(own)) ActiveGame = exe;
            }
            return;
        }

        if (ActiveGame is not null)
        {
            // Left the game with its own crosshair: back to the usual one.
            ActiveGame = null;
            if (s.CrosshairEnabled && !s.CrosshairOnlyInSavedGames
                && !(CrosshairStyle.IsProShape(s.Crosshair.Shape) && !_plan.IsUltimate))
                _crosshair.Show(s.Crosshair);
            else
                _crosshair.Hide();
            return;
        }

        // No saved game in front. Otherwise the page's switch decides, as before.
        if (s.CrosshairOnlyInSavedGames && _crosshair.IsShown) _crosshair.Hide();
    }

    private string? ForegroundProcess(out bool isOwnWindow)
    {
        isOwnWindow = false;
        var hwnd = GetForegroundWindow();
        if (hwnd == IntPtr.Zero) return null;
        GetWindowThreadProcessId(hwnd, out uint pid);
        if (pid == _ownPid) { isOwnWindow = true; return null; }
        try
        {
            using var p = Process.GetProcessById((int)pid);
            return (p.ProcessName + ".exe").ToLowerInvariant();
        }
        catch { return null; }
    }

    private async Task RefreshPlanIfStaleAsync()
    {
        if (_checkingPlan || DateTime.UtcNow - _planCheckedAt < TimeSpan.FromMinutes(5)) return;
        _checkingPlan = true;
        try
        {
            _plan = await _auth.PlanStatusAsync();
            _planCheckedAt = DateTime.UtcNow;
        }
        catch { /* asked again next time */ }
        finally { _checkingPlan = false; }
    }

    [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr hwnd, out uint pid);
}
