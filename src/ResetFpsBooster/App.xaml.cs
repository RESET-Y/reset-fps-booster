using System.Windows;
using System.Windows.Media.Animation;
using ResetFpsBooster.Core;
using ResetFpsBooster.Core.Utilities;
using ResetFpsBooster.Services;
using ResetFpsBooster.ViewModels;

namespace ResetFpsBooster;

public partial class App : Application
{
    private AppServices? _services;
    private bool _isShowingCrashDialog;

    protected override async void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        AppPaths.EnsureFoldersExist();
        var startupSettings = new SettingsService().Current;
        ThemeColorHelper.ApplyAccentColor(startupSettings.AccentColorHex);

        // Before any window exists, so the first frame is already in the
        // right language rather than flashing English and then switching.
        ResetFpsBooster.Core.Localization.Loc.Apply(startupSettings.Language);

        Resources.MergedDictionaries.Add(new ResourceDictionary
        {
            Source = new Uri("Themes/FrameBoostBetaTemplate.xaml", UriKind.Relative)
        });

        DispatcherUnhandledException += (_, args) =>
        {
            args.Handled = true;

            // Never show a modal dialog from inside a layout/render callback: if the same error
            // keeps re-triggering on every layout pass, a modal MessageBox would re-enter the
            // dispatcher and retrigger it again from inside itself, growing the stack until it
            // overflows. One dialog per crash burst is enough to inform the user.
            if (_isShowingCrashDialog) return;
            _isShowingCrashDialog = true;
            try
            {
                MessageBox.Show(
                    $"An unexpected error occurred and was ignored:\n\n{args.Exception.Message}",
                    "RESET FPS BOOSTER",
                    MessageBoxButton.OK,
                    MessageBoxImage.Warning);
            }
            finally
            {
                _isShowingCrashDialog = false;
            }
        };

        var splash = new SplashWindow();
        splash.Show();

        await splash.RunIntroAsync();

        ShowMainWindow();
        splash.Close();
    }

    protected override void OnExit(ExitEventArgs e)
    {
        // Restores any deprioritized background processes if the app is closed mid-boost —
        // otherwise they'd stay at BelowNormal priority until their own next restart.
        _services?.GameBoost.Stop();
        _services?.Crosshair.Hide();
        // The FrameBoost engine is a separate process holding a full-screen
        // overlay. Closing this window used to leave it running, and it has no
        // window of its own to close - the overlay simply stayed on the display
        // with no way left to remove it. Shutting it down is the app's job.
        _services?.FrameBoostBeta.Stop();
        // The picture goes back to Windows' own, whatever the app had changed.
        _services?.PictureWatch.Stop();
        _services?.FrameBoostAutoStart.Dispose();
        _services?.FrameBoostLive.Dispose();
        _services?.CrosshairGames.Dispose();
        _services?.Picture.Restore();
        base.OnExit(e);
    }

    private void ShowMainWindow()
    {
        _services = new AppServices();
        // A picture left changed by an earlier run (a crash) is put back first; then the player's picture is applied.
        _services.Picture.Restore();
        _services.PictureWatch.Start();
        _services.FrameBoostAutoStart.Start();
        _services.FrameBoostLive.Start();
        _services.CrosshairGames.Start();
        var mainViewModel = new MainViewModel(_services);

        var window = new MainWindow { DataContext = mainViewModel, Opacity = 0, Settings = _services.Settings };
        // Closing the window hides it to the tray. The FrameBoost engine draws a full-screen
        // overlay, so it must stop with the window - otherwise it stays over the game with no
        // visible way left to switch it off (one-monitor setups could not get out).
        window.StopOverlays = () => _services?.FrameBoostBeta.Stop();
        WindowBackdrop.ApplyDarkModeAndBackdrop(window);
        MainWindow = window;
        // The crosshair is a window of its own; left open it would keep the
        // app alive after the main window is closed.
        window.Closed += (_, _) => _services?.Crosshair.Hide();
        window.Show();

        var fadeIn = new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(250));
        window.BeginAnimation(UIElement.OpacityProperty, fadeIn);
    }
}
