using System.Diagnostics;
using System.Windows.Threading;
using ResetFpsBooster.Core.Models;
using ResetFpsBooster.Core.Picture;
using ResetFpsBooster.Games;

namespace ResetFpsBooster.Services;

/// <summary>
/// KEEPS THE PICTURE IN LINE WITH THE GAMES. Every few seconds it looks for a game from the library
/// that is running (apart from the programs on the ignore list). With auto-off, the picture goes to
/// Windows' own while a game runs and comes back when the game stops. Nothing is read from the game.
/// </summary>
public sealed class PictureWatcher : IDisposable
{
    private readonly IPictureService _picture;
    private readonly IGameLibraryService _library;
    private readonly ISettingsService _settings;
    private readonly IAuthService _auth;
    private readonly DispatcherTimer _timer;

    // Picture per game (Ultimate): the game whose own picture is on screen.
    private PlanStatus _plan = PlanStatus.Free;
    private DateTime _planCheckedAt = DateTime.MinValue;
    private bool _checkingPlan;

    public PictureWatcher(IPictureService picture, IGameLibraryService library, ISettingsService settings, IAuthService auth)
    {
        _picture = picture;
        _library = library;
        _settings = settings;
        _auth = auth;
        _timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(3) };
        _timer.Tick += (_, _) => Tick();
    }

    /// <summary>The library game that pauses the picture right now, or null.</summary>
    public string? PausingGame { get; private set; }

    /// <summary>The running game whose own picture (Ultimate) is shown right now, or null.</summary>
    public string? ProfileGame { get; private set; }

    /// <summary>The page applies a change at once: re-check now, and show a game's own picture again if one runs.</summary>
    public void CheckNow() => Tick();

    /// <summary>After a purchase or sign-in the plan is asked again at the next check.</summary>
    public void RefreshPlan() => _planCheckedAt = DateTime.MinValue;

    /// <summary>Raised after every check, so the page can show what is happening.</summary>
    public event EventHandler? Changed;

    public void Start()
    {
        _timer.Start();
        Tick();
    }

    public void Stop() => _timer.Stop();

    public void Dispose() => _timer.Stop();

    private void Tick()
    {
        PausingGame = FindRunningGame();

        var s = _settings.Current;

        // PICTURE PER GAME (Ultimate, 2026-12-19). A running game with its own
        // picture gets that picture - before the pause and the usual picture,
        // and whether or not it is on the pause list. Applied once on the
        // switch, not every check: setting the screens costs a moment.
        _ = RefreshPlanIfStaleAsync();
        var profileGame = _plan.IsUltimate && s.PictureGameProfiles.Count > 0 ? FindRunningGame(s.PictureGameProfiles.Keys) : null;
        if (profileGame is not null && s.PictureGameProfiles.TryGetValue(profileGame, out var own))
        {
            if (ProfileGame != profileGame || !_picture.IsApplied)
            {
                ProfileGame = profileGame;
                _picture.Apply(own);
            }
            Changed?.Invoke(this, EventArgs.Empty);
            return;
        }
        if (ProfileGame is not null)
        {
            // The game with its own picture has ended: back to the usual rule,
            // from scratch, since the screens still show that game's picture.
            ProfileGame = null;
            _picture.Restore();
        }

        var current = s.PictureCurrent;
        var wanted = !PictureMath.IsNeutral(current.Saturation, current.Brightness, current.Contrast);

        var action = PictureRules.Decide(s.PictureAutoOff, PausingGame is not null, wanted, _picture.IsApplied);
        if (action == PictureAction.Apply) _picture.Apply(current);
        else if (action == PictureAction.Restore) _picture.Restore();

        Changed?.Invoke(this, EventArgs.Empty);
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

    /// <param name="only">Look only for these games (by library name), ignore list or not.</param>
    private string? FindRunningGame(IEnumerable<string>? only = null)
    {
        var ignored = _settings.Current.PictureIgnoredGames;
        var wanted = only?.ToHashSet(StringComparer.OrdinalIgnoreCase);
        var games = _library.GetGames()
            .Where(g => !string.IsNullOrEmpty(g.ExecutablePath)
                        && (wanted is not null ? wanted.Contains(g.Name) : !ignored.Contains(g.Name, StringComparer.OrdinalIgnoreCase)))
            .ToList();
        if (games.Count == 0) return null;

        foreach (var process in Process.GetProcesses())
        {
            using (process)
            {
                try
                {
                    var match = games.FirstOrDefault(g => GameExecutable.IsSameProcess(g.ExecutablePath, process.ProcessName));
                    if (match is not null) return match.Name;
                }
                catch
                {
                    // Inaccessible process: skip it.
                }
            }
        }
        return null;
    }
}
