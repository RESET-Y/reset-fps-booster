namespace ResetFpsBooster.Core.Models;

public sealed class AppSettings
{
    public AppTheme Theme { get; set; } = AppTheme.Dark;
    public bool StartWithWindows { get; set; }
    public bool ShowToastNotifications { get; set; } = true;
    /// <summary>Closing the window (X, Alt+F4) keeps the app in the tray; it
    /// quits from the tray menu. Minimizing stays on the taskbar.</summary>
    public bool CloseToTray { get; set; } = true;
    public bool AutoScanOnStartup { get; set; }
    public bool ConfirmBeforeApplyingChanges { get; set; } = true;
    public bool EnableExperimentalOptimizations { get; set; }

    /// <summary>GitHub repository to check for updates against, as "owner/repo". Defaults to the
    /// official RESET FPS BOOSTER repo so update checks work out of the box with no setup —
    /// still overridable in Settings for anyone running a fork.</summary>
    public string UpdateRepository { get; set; } = "RESET-Y/reset-fps-booster";
    public bool AutoCheckForUpdates { get; set; } = true;
    public DateTime? LastUpdateCheckUtc { get; set; }

    /// <summary>Accent color as "#RRGGBB". Applied on the next app start (see ThemeColorHelper).</summary>
    public string AccentColorHex { get; set; } = "#E8121F";

    /// <summary>When true, the app launches at logon already elevated (via a Task Scheduler
    /// entry with "Run with highest privileges") instead of the plain, non-admin Run key —
    /// so there's no UAC prompt to click through every boot.</summary>
    public bool StartWithWindowsAsAdmin { get; set; }

    /// <summary>When true, a background watcher deprioritizes other processes while a detected
    /// game is running and restores them the moment it exits. Streaming/broadcast and voice-chat
    /// software is always left untouched. Off by default — this runs continuously in the
    /// background, so it's opt-in rather than a one-time tweak.</summary>
    public bool EnableGameBoost { get; set; }

    /// <summary>The refresh rate of the monitor the user plays on, as the user
    /// chose it. FrameBoost recommends capping the game at half of it. Chosen,
    /// not detected: with two monitors, reading the primary one picked the
    /// wrong display often enough to be asked to go.</summary>
    public int FrameBoostDisplayHz { get; set; } = 144;

    /// <summary>FrameBoost generation factor: 0 = auto, 2 = one generated frame per real
    /// frame, 3 = two. Read by the engine once at launch.</summary>
    public int FrameBoostFactor { get; set; } = 2;

    /// <summary>Auto mode (FrameBoostFactor 0): the frames a second the screen
    /// should get; 0 = the monitor refresh rate picked on the page.</summary>
    public int FrameBoostAutoFps { get; set; }

    /// <summary>The program (e.g. "r5apex_dx12.exe") whose window was last picked
    /// for FrameBoost, so the list preselects the same game next time. The
    /// window handle itself changes on every game start and is not kept.</summary>
    public string? FrameBoostLastProcess { get; set; }

    /// <summary>Smooth Motion slider, 0..100. 50 = every frame smeared over one
    /// full frame of motion; the slider scales it from a quarter to twice that.</summary>
    public int SmoothMotionStrength { get; set; } = 50;

    /// <summary>Which monitor Smooth Motion covers when it runs on its own:
    /// 0 = the primary, then the others in Windows' order.</summary>
    public int SmoothMotionScreen { get; set; }

    /// <summary>The game (e.g. "r5apex_dx12.exe") whose window Smooth Motion
    /// last covered, so it is picked again: capturing the game window was
    /// measured smoother than the whole screen (no repeated frames). Null =
    /// never chosen, follow FrameBoost's last game; empty = the user chose a
    /// whole screen on purpose.</summary>
    public string? SmoothMotionLastProcess { get; set; }

    /// <summary>The crosshair overlay's look, kept between sessions.</summary>
    public CrosshairStyle Crosshair { get; set; } = new();

    /// <summary>Whether the crosshair was on when the app last closed. It comes
    /// back on at the next start once premium is confirmed.</summary>
    public bool CrosshairEnabled { get; set; }

    /// <summary>Crosshair per game (Ultimate): process name in lower case -> that game's own crosshair.</summary>
    public Dictionary<string, CrosshairStyle> CrosshairGameProfiles { get; set; } = new();

    /// <summary>Show the crosshair only while a game with its own crosshair is in front.</summary>
    public bool CrosshairOnlyInSavedGames { get; set; }

    /// <summary>Sens-Finder: the game last chosen, the mouse's DPI, and each game's own sensitivity,
    /// field of view and resolution (by game name), so the next test starts from the same values.</summary>
    public ResetFpsBooster.Core.Sensitivity.SensGame SensGame { get; set; } = ResetFpsBooster.Core.Sensitivity.SensGame.CounterStrike2;
    public int SensDpi { get; set; } = 800;
    public Dictionary<string, SensGameProfile> SensProfiles { get; set; } = new();

    /// <summary>The backup made before the last change to Apex Legends' settings files, so
    /// "restore" on the Apex Config page can undo exactly that change. Null once restored.</summary>
    public string? ApexSnapshotId { get; set; }

    /// <summary>The same for a change made to autoexec.cfg.</summary>
    public string? ApexAutoexecSnapshotId { get; set; }

    /// <summary>Where the Apex Config page keeps the settings: the game's settings files or autoexec.cfg.</summary>
    public ResetFpsBooster.Core.Apex.ApexTarget ApexTarget { get; set; } = ResetFpsBooster.Core.Apex.ApexTarget.SettingsFiles;

    /// <summary>Sidebar groups the user folded, by id. Analysis starts folded: it is looked at
    /// now and then, the tools above it are used every day.</summary>
    public List<string> NavCollapsedGroups { get; set; } = new() { "analysis" };

    /// <summary>FrameBoost per game (Ultimate): process name in lower case -> saved mode.</summary>
    public Dictionary<string, FrameBoostGameProfile> FrameBoostGameProfiles { get; set; } = new();

    /// <summary>Live display in game while FrameBoost runs (Ultimate).</summary>
    public bool FrameBoostLiveOverlay { get; set; } = true;

    /// <summary>The picture the player set on the Picture page: saturation, brightness and contrast, -100..100.</summary>
    public PicturePreset PictureCurrent { get; set; } = new();

    /// <summary>Picture per game (Ultimate): library game name -> its own saturation, brightness and contrast,
    /// shown while that game runs instead of the usual picture or the pause.</summary>
    public Dictionary<string, PicturePreset> PictureGameProfiles { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>The player's own presets (the built-in ones are not stored).</summary>
    public List<PicturePreset> PictureCustomPresets { get; set; } = new();

    /// <summary>The preset the picture came from, for the highlight; null after a slider was moved.</summary>
    public string? PictureActivePresetId { get; set; }

    /// <summary>Pause the picture while a game from the library runs, back to Windows' own picture.</summary>
    public bool PictureAutoOff { get; set; } = true;

    /// <summary>Library entries that do not pause the picture (programs that are not games).</summary>
    public List<string> PictureIgnoredGames { get; set; } = new() { "Wallpaper Engine", "Fab UE Plugin" };

    /// <summary>What the screens had before the app changed them; null when the app has changed nothing.</summary>
    public PictureOriginals? PictureOriginal { get; set; }

    /// <summary>The app language ("en", "de", "ru"). Null until the user picks
    /// one, which means: follow Windows if we offer its language, else English.</summary>
    public string? Language { get; set; }

    /// <summary>Dashboard widgets the user removed, by id (see DashboardWidgetSet).
    /// Everything not listed is shown, so a widget added in a later version
    /// appears on its own.</summary>
    public List<string> DashboardHiddenWidgets { get; set; } = new();
}
