namespace ResetFpsBooster.Core.Models;


// Real values only — every field stays null until the native engine's own
// log actually reports it. Never fabricated, never a placeholder number.
public sealed class FrameBoostBetaTelemetry
{
    /// What the game itself delivers, from the measured interval between frames
    /// that carry new content. This is the number a player recognises as "my FPS".
    public double? SourceFps { get; init; }

    /// Real frames presented UNCHANGED. On the clock-driven path this is a small
    /// share by design: a frame whose phase lands mid-interval is shown as an
    /// interpolation of itself and its neighbour rather than skipped, so a low
    /// number here does not mean frames were lost.
    public double? NativeFps { get; init; }
    public double? GeneratedFps { get; init; }
    public double? OutputFps { get; init; }
    public double? PollTimeMs { get; init; }
    public double? CaptureLatencyMs { get; init; }

    // How old the newest real frame is by the time it is actually on screen -
    // capture latency plus everything the engine adds after it. This is the
    // number a player feels, so it is reported separately rather than folded
    // into CaptureLatencyMs.
    public double? OnScreenAgeMs { get; init; }
    /// Capture to on screen, the engine's own mean for the last second.
    public double? PipelineLatencyMs { get; init; }

    // The display the boost is running on. The panel needs it to say whether
    // doubling can still reach the screen: above half the refresh rate the
    // generated frames exist but the monitor has no window left to show them.
    public double? DisplayHz { get; init; }

    // Frames per second that arrived unchanged - the compositor republishing a
    // screen nobody is changing. Together with NativeFps this separates a
    // still picture (nothing to double) from a capture that has stopped
    // delivering (a real fault). Both read as "Native FPS: 0" on their own.
    public double? DuplicateFps { get; init; }

    // 1 while doubling is active, 0 while the engine stands aside because the
    // display is already full. A state, not a fault.
    public double? DoublingActive { get; init; }

    // 1 when generation is paused because the game is using the whole GPU.
    // A different reason from "the display is already full", and the panel
    // should not blame the wrong one.
    public double? NoGpuRoom { get; init; }
    public double? MotionEstimationGpuMs { get; init; }
    public double? InterpolationGpuMs { get; init; }
    public DateTime? LastUpdatedUtc { get; init; }
}

/// FRAMEBOOST PER GAME (Ultimate, 2026-12-19): the mode a game was last saved
/// with, keyed by its process name in lower case ("aces.exe"). With AutoStart
/// the watcher turns FrameBoost on with these settings as soon as the game's
/// window is in front, and the engine stops by itself when that window goes.
public sealed class FrameBoostGameProfile
{
    /// The window title when it was saved, only for the list on the page.
    public string DisplayName { get; set; } = "";
    /// 0 = Auto, otherwise 2 to 10.
    public int Factor { get; set; } = 2;
    public int AutoFps { get; set; }
    public bool LowLatency { get; set; }
    public bool AutoStart { get; set; } = true;
}
