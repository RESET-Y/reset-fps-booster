using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using ResetFpsBooster.Core.Models;

namespace ResetFpsBooster.Services;

/// <summary>
/// THE LIVE DISPLAY IN GAME (Ultimate, 2026-12-19): a small label in a corner
/// of the screen while FrameBoost runs - "28 → 144 FPS · 5x · 27 ms".
///
/// The numbers are the ones the engine writes into its log every second
/// anyway (game frames in, frames out, capture-to-screen latency), read the
/// same way the FrameBoost page reads them. Nothing new is measured and
/// nothing is read from the game, so it costs the engine nothing.
///
/// The window is the crosshair's kind: click-through, never takes focus,
/// always on top, and excluded from screen capture - so FrameBoost cannot
/// pick it up and blend it into a generated frame, and it does not show in a
/// recording. It sits on the monitor the game is on.
/// </summary>
public sealed class FrameBoostLiveOverlay : IDisposable
{
    private readonly IFrameBoostBetaService _frameBoost;
    private readonly ISettingsService _settings;
    private readonly IAuthService _auth;
    private readonly DispatcherTimer _timer;

    private Window? _window;
    private TextBlock? _text;
    private PlanStatus _plan = PlanStatus.Free;
    private DateTime _planCheckedAt = DateTime.MinValue;
    private bool _checkingPlan;

    public FrameBoostLiveOverlay(IFrameBoostBetaService frameBoost, ISettingsService settings, IAuthService auth)
    {
        _frameBoost = frameBoost;
        _settings = settings;
        _auth = auth;
        _timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(500) };
        _timer.Tick += (_, _) => Tick();
    }

    public void Start() => _timer.Start();

    public void Dispose()
    {
        _timer.Stop();
        _window?.Close();
        _window = null;
    }

    /// <summary>After a purchase or sign-in the plan is asked again at the next tick.</summary>
    public void RefreshPlan() => _planCheckedAt = DateTime.MinValue;

    private void Tick()
    {
        if (!_settings.Current.FrameBoostLiveOverlay || !_frameBoost.FrameBoostOn)
        {
            Hide();
            return;
        }
        _ = RefreshPlanIfStaleAsync();
        if (!_plan.IsUltimate) { Hide(); return; }

        var t = _frameBoost.ReadLatestTelemetry();
        // No numbers from the engine yet (its first second): say nothing
        // rather than show a zero as if it were measured.
        if (t.SourceFps is not { } src || t.OutputFps is not { } outFps)
        {
            Hide();
            return;
        }

        var text = $"{src:0} → {outFps:0} FPS";
        if (src >= 1) text += $" · {Math.Round(outFps / src):0}x";
        if (t.PipelineLatencyMs is { } lat) text += $" · {lat:0} ms";
        Show(text);
    }

    private void Show(string text)
    {
        EnsureWindow();
        _text!.Text = text;
        if (!_window!.IsVisible) _window.Show();
        Place();
    }

    private void Hide()
    {
        if (_window is { IsVisible: true }) _window.Hide();
    }

    private void EnsureWindow()
    {
        if (_window is not null) return;

        _text = new TextBlock
        {
            FontFamily = new FontFamily("Consolas"),
            FontSize = 14,
            FontWeight = FontWeights.SemiBold,
            Foreground = new SolidColorBrush(Color.FromRgb(0xF2, 0xF2, 0xF2)),
        };
        var pill = new Border
        {
            Background = new SolidColorBrush(Color.FromArgb(0xB0, 0x0B, 0x0B, 0x0F)),
            BorderBrush = new SolidColorBrush(Color.FromArgb(0xC0, 0xE5, 0x1D, 0x2E)),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(3),
            Padding = new Thickness(8, 3, 8, 3),
            Child = _text,
        };
        _window = new Window
        {
            WindowStyle = WindowStyle.None,
            AllowsTransparency = true,
            Background = Brushes.Transparent,
            ResizeMode = ResizeMode.NoResize,
            ShowInTaskbar = false,
            ShowActivated = false,
            Topmost = true,
            Focusable = false,
            IsHitTestVisible = false,
            SizeToContent = SizeToContent.WidthAndHeight,
            WindowStartupLocation = WindowStartupLocation.Manual,
            Left = -32000, Top = -32000,
            Title = "RESET FrameBoost Live",
            Content = pill,
        };
        _window.SourceInitialized += (_, _) =>
        {
            var hwnd = new WindowInteropHelper(_window).Handle;
            var ex = GetWindowLong(hwnd, GWL_EXSTYLE);
            SetWindowLong(hwnd, GWL_EXSTYLE, ex | WS_EX_TRANSPARENT | WS_EX_LAYERED | WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE);
            SetWindowDisplayAffinity(hwnd, WDA_EXCLUDEFROMCAPTURE);
        };
    }

    // Top-left corner of the monitor under the window in front (the game),
    // 12 px in. Re-placed every tick, which also takes the top spot back from
    // the game and FrameBoost's own overlay, as the crosshair does.
    private void Place()
    {
        if (_window is null) return;
        var hwnd = new WindowInteropHelper(_window).Handle;
        if (hwnd == IntPtr.Zero) return;

        var monitor = MonitorFromWindow(GetForegroundWindow(), MONITOR_DEFAULTTOPRIMARY);
        var info = new MONITORINFO { cbSize = Marshal.SizeOf<MONITORINFO>() };
        if (!GetMonitorInfo(monitor, ref info)) return;
        SetWindowPos(hwnd, HWND_TOPMOST, info.rcMonitor.Left + 12, info.rcMonitor.Top + 12, 0, 0,
                     SWP_NOSIZE | SWP_NOACTIVATE | SWP_NOOWNERZORDER);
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

    private const int GWL_EXSTYLE = -20;
    private const int WS_EX_TRANSPARENT = 0x20;
    private const int WS_EX_TOOLWINDOW = 0x80;
    private const int WS_EX_LAYERED = 0x80000;
    private const int WS_EX_NOACTIVATE = 0x08000000;
    private const uint WDA_EXCLUDEFROMCAPTURE = 0x11;
    private static readonly IntPtr HWND_TOPMOST = new(-1);
    private const uint SWP_NOSIZE = 0x0001;
    private const uint SWP_NOACTIVATE = 0x0010;
    private const uint SWP_NOOWNERZORDER = 0x0200;
    private const uint MONITOR_DEFAULTTOPRIMARY = 1;

    [StructLayout(LayoutKind.Sequential)]
    private struct RECT { public int Left, Top, Right, Bottom; }

    [StructLayout(LayoutKind.Sequential)]
    private struct MONITORINFO { public int cbSize; public RECT rcMonitor; public RECT rcWork; public uint dwFlags; }

    [DllImport("user32.dll")] private static extern int GetWindowLong(IntPtr hwnd, int index);
    [DllImport("user32.dll")] private static extern int SetWindowLong(IntPtr hwnd, int index, int value);
    [DllImport("user32.dll")] private static extern bool SetWindowDisplayAffinity(IntPtr hwnd, uint affinity);
    [DllImport("user32.dll")] private static extern bool SetWindowPos(IntPtr hwnd, IntPtr after, int x, int y, int cx, int cy, uint flags);
    [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] private static extern IntPtr MonitorFromWindow(IntPtr hwnd, uint flags);
    [DllImport("user32.dll")] private static extern bool GetMonitorInfo(IntPtr monitor, ref MONITORINFO info);
}
