using System.Diagnostics;
using System.Globalization;
using System.IO;
using ResetFpsBooster.Core.Models;
using ResetFpsBooster.Core.Utilities;

namespace ResetFpsBooster.Services;

/// <summary>
/// Manages the RESET FRAMEBOOST BETA native engine (FrameBoostBeta.exe) — a
/// completely separate process from this app and from any running game.
/// This service only ever launches that engine as an ordinary child process
/// and tails the log file it writes. It never touches a game: no memory
/// access, no injection, nothing but the public screen-capture API the
/// engine itself uses.
/// </summary>
public sealed class FrameBoostBetaService : IFrameBoostBetaService, IDisposable
{
    private Process? _process;

    public bool IsRunning => _process is { HasExited: false };

    // ONE ENGINE, TWO FEATURES. FrameBoost and Smooth Motion are separate
    // switches for the user, but both need the same capture and overlay, and
    // the engine allows one instance at a time. So this keeps what each switch
    // wants and (re)starts the engine with the combination: generation on or
    // off ("nogen"), blur on or off ("smooth"). Switching restarts it, which
    // takes a moment; both features read their settings at launch anyway.
    private bool _frameBoost;
    private bool _smooth;
    private bool _lowLatency;
    private int _factor = 2;
    private int _autoFps;
    private long _window;
    private int _hz;
    private int _screen;
    private long _smoothWindow;
    private int _strength = 50;

    public bool FrameBoostOn => _frameBoost && IsRunning;
    public bool SmoothMotionOn => _smooth && IsRunning;

    // WHY IT ENDED. "FrameBoost stopped on its own" told nobody anything: a
    // friend of Lukas's hit it with no log file at all, and the cause could
    // only be guessed. The exit code and whether the engine reached its first
    // log line separate the cases - Windows refused to load it (DLL or entry
    // point missing, blocked by Smart App Control or an antivirus) versus the
    // engine starting and giving up for a reason it logged itself.
    public string? LastExitReason
    {
        get
        {
            if (_process is not { HasExited: true } p) return null;
            int code;
            try { code = p.ExitCode; } catch { return null; }
            var hex = unchecked((uint)code).ToString("X8");
            var known = unchecked((uint)code) switch
            {
                0xC0000135 => "DLL missing",
                0xC0000139 => "Windows too old (entry point missing)",
                0xC0000022 => "access denied - blocked by Smart App Control or an antivirus?",
                0xC0000409 or 0xC0000005 => "crashed",
                _ => null
            };
            var logged = EngineLogTouchedSince(_startedAt) ? "log written" : "no log line - it never got to start";
            return $"code 0x{hex}{(known is null ? "" : " = " + known)}, {logged}";
        }
    }

    private DateTime _startedAt;

    private static bool EngineLogTouchedSince(DateTime t)
    {
        try
        {
            var log = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                                   "ResetFpsBooster", "Logs", "framebooost_beta.log");
            return File.Exists(log) && File.GetLastWriteTime(log) >= t.AddSeconds(-1);
        }
        catch { return false; }
    }
    public event EventHandler? StateChanged;

    public string? StartFrameBoost(bool lowLatency, int factor, int autoFps, long gameWindow, int displayHz)
    {
        _frameBoost = true;
        _lowLatency = lowLatency;
        _factor = factor == 0 ? 0 : Math.Clamp(factor, 2, 10);
        _autoFps = autoFps > 0 ? autoFps : displayHz;
        _window = gameWindow;
        _hz = displayHz;
        return Relaunch();
    }

    public void StopFrameBoost()
    {
        _frameBoost = false;
        if (_smooth) Relaunch(); else StopProcess();
        StateChanged?.Invoke(this, EventArgs.Empty);
    }

    public string? SetSmoothMotion(bool on, int screen, long window, int strength)
    {
        _smooth = on;
        _screen = screen;
        _smoothWindow = window;
        _strength = strength;
        SmoothMotionScreens.WriteStrength(strength);
        if (on || _frameBoost) return Relaunch();
        StopProcess();
        StateChanged?.Invoke(this, EventArgs.Empty);
        return null;
    }

    public void Stop()
    {
        _frameBoost = false;
        _smooth = false;
        StopProcess();
        StateChanged?.Invoke(this, EventArgs.Empty);
    }

    private string? Relaunch()
    {
        // With FrameBoost on, one engine does both on FrameBoost's game window;
        // Smooth Motion alone uses its own choice - a monitor or a window.
        var error = Launch(_frameBoost && _lowLatency, _frameBoost ? _window : _smoothWindow, _smooth, !_frameBoost,
                           _frameBoost ? _hz : 0);
        if (error is not null) { _frameBoost = false; _smooth = false; }
        StateChanged?.Invoke(this, EventArgs.Empty);
        return error;
    }

    private string? Launch(bool lowLatency, long gameWindow, bool smoothMotion, bool noGeneration, int displayHz)
    {
        // Smooth Motion on its own covers a whole monitor unless a game window
        // was picked; either way the engine reads the refresh rate itself.
        var screenOnly = smoothMotion && noGeneration && gameWindow == 0;
        StopProcess();

        string exePath = Path.Combine(AppContext.BaseDirectory, "FrameBoostBeta", "FrameBoostBeta.exe");
        if (!File.Exists(exePath))
            return $"FrameBoost engine not found at {exePath}.";

        try
        {
            var psi = new ProcessStartInfo
            {
                FileName = exePath,
                // WINDOW capture, and the display-slot wait.
                //
                // This was "no arguments at all" - monitor capture - because
                // window capture used to stall the moment the overlay covered
                // the game: Windows stops drawing what it believes is hidden,
                // which starved the very frames FrameBoost needs. Measured back
                // then: 32-35 duplicate frames a second and gaps up to 485 ms.
                //
                // That failure is fixed at its source. The overlay is created
                // one step below opaque (alpha 254), which Windows does not
                // count as an occluder, so the game keeps rendering underneath.
                // Window capture measured 0 duplicates a second through a full
                // day of testing on 2026-09-14, against 45-96 with the monitor
                // path, and it is the single largest quality win the engine
                // has had.
                //
                // "slotwait" holds each present until the display can actually
                // show it, which is what every measurement today was taken
                // with: 72 -> 144 fps at 0.3 ms jitter and 0% missed slots.
                //
                // Hotkeys stay off deliberately. Even behind CTRL+ALT they were
                // being triggered from inside the game - one session silently
                // turned off the frame buffer and raised the generation factor,
                // and the judder came back. Started from here, the tuned
                // configuration is the only one that runs.
                // `lowlatency` also turns the half-interval hold off, which is
                // the larger single lever: it costs about half a source
                // interval, 8.8 ms at 57 fps, against the 2-3 ms the quality
                // reduction buys.
                //
                // `hwnd` names the game window the user picked from the list,
                // so the engine captures exactly that one. Without it (the
                // "automatic" choice) the engine falls back to its five-second
                // countdown and takes whatever is in front.
                //
                // `smooth` turns on Smooth Motion, `nogen` runs it without
                // FrameBoost's generated frames, and `hz` hands over the refresh
                // rate picked in the app so the engine sizes the blur for the
                // display the user actually plays on.
                Arguments = screenOnly
                    ? $"screen {_screen} slotwait smooth {SmoothMotionScreens.Multiplier(_strength).ToString("0.###", CultureInfo.InvariantCulture)} nogen"
                    : (lowLatency ? "window slotwait lowlatency" : "window slotwait")
                          + (gameWindow != 0 ? $" hwnd {gameWindow}" : "")
                          + (smoothMotion ? $" smooth {SmoothMotionScreens.Multiplier(_strength).ToString("0.###", CultureInfo.InvariantCulture)}" : "")
                          + (noGeneration ? " nogen" : "")
                          + (!noGeneration && _factor == 0 && _autoFps > 0 ? $" autofps {_autoFps}" : "")
                          + (!noGeneration && _factor > 2 ? $" factor {_factor}" : "")
                          + (displayHz > 0 ? $" hz {displayHz}" : ""),
                UseShellExecute = false,
                CreateNoWindow = false,
            };
            _startedAt = DateTime.Now;
            _process = Process.Start(psi);
            return _process is null ? "Failed to start the FrameBoost engine process." : null;
        }
        catch (Exception ex)
        {
            return $"Failed to start FrameBoost: {ex.Message}";
        }
    }

    private void StopProcess()
    {
        if (_process is { HasExited: false })
        {
            try { _process.CloseMainWindow(); if (!_process.WaitForExit(2000)) _process.Kill(); }
            catch { /* best-effort - never let a shutdown failure here surface as a crash */ }
        }
        _process?.Dispose();
        _process = null;
    }

    public FrameBoostBetaTelemetry ReadLatestTelemetry()
    {
        try
        {
            string logPath = Path.Combine(AppPaths.LogsFolder, "framebooost_beta.log");
            if (!File.Exists(logPath)) return new FrameBoostBetaTelemetry();

            // READ THE TAIL, NOT THE FILE.
            //
            // This used to scan from the first byte on every call, and it is
            // called from a DispatcherTimer every 500 ms - on the UI thread. The
            // engine writes a 2.5 KB telemetry line every second, so the log
            // grows about 9 MB an hour and never stopped: it reached 122 MB in
            // one evening of testing.
            //
            // A quarter of a gigabyte of text parsing per second, on the thread
            // that draws the window, beside the game the whole product exists to
            // help. The timer cannot possibly keep its interval, so the number
            // shown is from whenever the last scan happened to finish - which is
            // why the panel disagreed with the log it was reading.
            //
            // 256 KB is about a hundred telemetry lines, far more than the one
            // needed, and it does not grow.
            const int kTailBytes = 256 * 1024;
            using var stream = new FileStream(logPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            if (stream.Length > kTailBytes)
            {
                stream.Seek(-kTailBytes, SeekOrigin.End);
            }
            using var reader = new StreamReader(stream);
            // The first line after a seek is very likely cut in half; skipping it
            // costs nothing, because the line wanted is the last one.
            if (stream.Position > 0) reader.ReadLine();
            string? lastMatchLine = null;
            string? line;
            while ((line = reader.ReadLine()) != null)
            {
                if (line.Contains("Native FPS:")) lastMatchLine = line;
            }

            if (lastMatchLine is null) return new FrameBoostBetaTelemetry();

            return new FrameBoostBetaTelemetry
            {
                SourceFps = ReadField(lastMatchLine, "Source FPS"),
                NativeFps = ReadField(lastMatchLine, "Native FPS"),
                GeneratedFps = ReadField(lastMatchLine, "Generated FPS"),
                OutputFps = ReadField(lastMatchLine, "Output FPS"),
                PollTimeMs = ReadField(lastMatchLine, "Poll time"),
                CaptureLatencyMs = ReadField(lastMatchLine, "Capture latency (real, avg)"),
                OnScreenAgeMs = ReadField(lastMatchLine, "On-screen age"),
                PipelineLatencyMs = ReadField(lastMatchLine, "Pipeline latency"),
                DisplayHz = ReadField(lastMatchLine, "Display Hz"),
                DuplicateFps = ReadField(lastMatchLine, "Duplicate frames skipped/s"),
                DoublingActive = lastMatchLine.Contains("Doubling: on", StringComparison.Ordinal) ? 1 : 0,
                NoGpuRoom = lastMatchLine.Contains("no GPU room", StringComparison.Ordinal) ? 1 : 0,
                MotionEstimationGpuMs = ReadField(lastMatchLine, "Motion estimation GPU"),
                InterpolationGpuMs = ReadField(lastMatchLine, "Interpolation GPU"),
                LastUpdatedUtc = DateTime.UtcNow,
            };
        }
        catch
        {
            // Log file locked/mid-write/missing - honestly report "no data" rather than guessing.
            return new FrameBoostBetaTelemetry();
        }
    }

    /// Reads one "Name: value" field out of a telemetry line, wherever it sits.
    ///
    /// Deliberately not one big regex over the whole line: the engine's
    /// telemetry gained a dozen fields in a single day of measurement work, and
    /// a pattern that pins the order silently stops matching every time one is
    /// inserted - showing an empty panel rather than an error. Reading each
    /// field by name survives that, and a field that genuinely is not reported
    /// (the engine writes "N/A") stays null rather than becoming a made-up zero.
    private static double? ReadField(string line, string name)
    {
        int keyIndex = line.IndexOf(name + ":", StringComparison.Ordinal);
        if (keyIndex < 0) return null;

        int valueStart = keyIndex + name.Length + 1;
        int valueEnd = line.IndexOf('|', valueStart);
        if (valueEnd < 0) valueEnd = line.Length;

        // The value may carry a unit or further detail ("6.94 ms", "6.6 ms avg,
        // 13.4 ms max") - the leading number is the one meant.
        var span = line.AsSpan(valueStart, valueEnd - valueStart).Trim();
        int length = 0;
        while (length < span.Length && (char.IsDigit(span[length]) || span[length] == '.' || span[length] == '-'))
            length++;
        if (length == 0) return null; // "N/A" and anything else non-numeric

        return double.TryParse(span[..length], NumberStyles.Float, CultureInfo.InvariantCulture, out var value)
            ? value
            : null;
    }

    public void Dispose() => Stop();

}
