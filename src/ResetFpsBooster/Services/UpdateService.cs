using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text.Json;
using ResetFpsBooster.Core.Models;
using ResetFpsBooster.Core.Utilities;

namespace ResetFpsBooster.Services;

/// <summary>
/// Checks GitHub Releases for a newer version. GitHub's public releases API needs no
/// authentication for public repos, which keeps this genuinely simple and free to run — no
/// backend of our own to host or maintain. If no repository is configured yet, every call
/// reports that honestly instead of failing silently or pretending to be up to date.
/// </summary>
public sealed class UpdateService : IUpdateService
{
    private readonly ISettingsService _settingsService;
    private static readonly HttpClient Http = CreateHttpClient();

    public string CurrentVersion => AppVersionInfo.Current;

    public UpdateCheckResult? LastResult { get; private set; }

    /// <summary>
    /// EARLY ACCESS (Ultimate, 2026-12-20). Answers whether this user may get
    /// pre-releases. Set once the account service exists; null = never.
    ///
    /// An early version is a GitHub release marked "pre-release". Everyone
    /// else keeps asking releases/latest, which never returns one, so they get
    /// it only once it is published as a normal release a week later.
    /// </summary>
    public Func<Task<bool>>? EarlyAccessCheck { get; set; }

    public UpdateService(ISettingsService settingsService)
    {
        _settingsService = settingsService;
    }

    public async Task<UpdateCheckResult> CheckForUpdateAsync(CancellationToken ct = default)
    {
        var result = await CheckForUpdateCoreAsync(ct);
        LastResult = result;
        return result;
    }

    private async Task<UpdateCheckResult> CheckForUpdateCoreAsync(CancellationToken ct)
    {
        var repository = _settingsService.Current.UpdateRepository?.Trim();

        if (string.IsNullOrEmpty(repository) || !repository.Contains('/'))
        {
            return new UpdateCheckResult
            {
                Success = false,
                CurrentVersion = CurrentVersion,
                ErrorMessage = "No update repository configured yet. Set it in Settings as \"owner/repo\"."
            };
        }

        try
        {
            var early = await TryEarlyAccessAsync(repository, ct);
            if (early is not null) return early;

            using var response = await Http.GetAsync($"https://api.github.com/repos/{repository}/releases/latest", ct);

            if (!response.IsSuccessStatusCode)
            {
                var reason = response.StatusCode == System.Net.HttpStatusCode.NotFound
                    ? "Repository or release not found. Check the \"owner/repo\" value and that a release has been published."
                    : $"GitHub returned {(int)response.StatusCode} ({response.ReasonPhrase}).";
                return new UpdateCheckResult { Success = false, CurrentVersion = CurrentVersion, ErrorMessage = reason };
            }

            await using var stream = await response.Content.ReadAsStreamAsync(ct);
            using var doc = await JsonDocument.ParseAsync(stream, cancellationToken: ct);
            return FromRelease(doc.RootElement, earlyAccess: false);
        }
        catch (TaskCanceledException)
        {
            return new UpdateCheckResult { Success = false, CurrentVersion = CurrentVersion, ErrorMessage = "The update check timed out." };
        }
        catch (HttpRequestException ex)
        {
            return new UpdateCheckResult { Success = false, CurrentVersion = CurrentVersion, ErrorMessage = $"Could not reach GitHub: {ex.Message}" };
        }
        catch (Exception ex)
        {
            return new UpdateCheckResult { Success = false, CurrentVersion = CurrentVersion, ErrorMessage = $"Unexpected error while checking for updates: {ex.Message}" };
        }
    }

    // Ultimate only: the newest pre-release, if it is newer than this version.
    // Null means "no early version for this user" and the normal check runs;
    // any trouble here also falls back to it.
    private async Task<UpdateCheckResult?> TryEarlyAccessAsync(string repository, CancellationToken ct)
    {
        if (EarlyAccessCheck is null) return null;
        try
        {
            if (!await EarlyAccessCheck()) return null;
            using var response = await Http.GetAsync($"https://api.github.com/repos/{repository}/releases?per_page=10", ct);
            if (!response.IsSuccessStatusCode) return null;
            await using var stream = await response.Content.ReadAsStreamAsync(ct);
            using var doc = await JsonDocument.ParseAsync(stream, cancellationToken: ct);
            foreach (var release in doc.RootElement.EnumerateArray())
            {
                if (release.TryGetProperty("draft", out var d) && d.GetBoolean()) continue;
                if (!(release.TryGetProperty("prerelease", out var p) && p.GetBoolean())) continue;
                var result = FromRelease(release, earlyAccess: true);
                return result.Success && result.IsUpdateAvailable ? result : null;
            }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
        catch { /* the normal check decides */ }
        return null;
    }

    private UpdateCheckResult FromRelease(JsonElement root, bool earlyAccess)
    {
        {
            var tagName = root.TryGetProperty("tag_name", out var tag) ? tag.GetString() : null;
            var body = root.TryGetProperty("body", out var b) ? b.GetString() : null;

            if (string.IsNullOrWhiteSpace(tagName))
                return new UpdateCheckResult { Success = false, CurrentVersion = CurrentVersion, ErrorMessage = "The latest release has no version tag." };

            string? downloadUrl = null;
            if (root.TryGetProperty("assets", out var assets) && assets.ValueKind == JsonValueKind.Array)
            {
                foreach (var asset in assets.EnumerateArray())
                {
                    var name = asset.TryGetProperty("name", out var n) ? n.GetString() ?? string.Empty : string.Empty;
                    if (name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
                    {
                        downloadUrl = asset.TryGetProperty("browser_download_url", out var u) ? u.GetString() : null;
                        break;
                    }
                }
            }

            var latestVersion = tagName.TrimStart('v', 'V');
            var isNewer = IsNewer(latestVersion, CurrentVersion);

            _settingsService.Current.LastUpdateCheckUtc = DateTime.UtcNow;
            _settingsService.Save();

            return new UpdateCheckResult
            {
                Success = true,
                IsUpdateAvailable = isNewer,
                CurrentVersion = CurrentVersion,
                LatestVersion = latestVersion,
                DownloadUrl = downloadUrl,
                // Said where every update is shown (pop-up and Settings): this one is early.
                ReleaseNotes = earlyAccess ? Core.Localization.Loc.T("Set.UpdEarlyAccess") + (string.IsNullOrWhiteSpace(body) ? "" : "\n\n" + body) : body,
                IsEarlyAccess = earlyAccess
            };
        }
    }

    // Numeric versions decide. On a tie, a plain version beats one with a
    // suffix: someone on the early 1.6.0-early is offered the normal 1.6.0.
    private static bool IsNewer(string latest, string current)
    {
        if (!TryCompareVersions(latest, current, out var comparison)) return false;
        if (comparison != 0) return comparison > 0;
        static bool Suffixed(string v) => v.SkipWhile(c => char.IsDigit(c) || c == '.').Any();
        return Suffixed(current) && !Suffixed(latest);
    }

    public async Task<string> DownloadUpdateAsync(string downloadUrl, IProgress<UpdateDownloadProgress>? progress, CancellationToken ct = default)
    {
        var destination = Path.Combine(Path.GetTempPath(), $"ResetFpsBooster_Update_{Guid.NewGuid():N}.exe");

        using var response = await Http.GetAsync(downloadUrl, HttpCompletionOption.ResponseHeadersRead, ct);
        response.EnsureSuccessStatusCode();

        var totalBytes = response.Content.Headers.ContentLength;
        await using var contentStream = await response.Content.ReadAsStreamAsync(ct);
        await using var fileStream = new FileStream(destination, FileMode.Create, FileAccess.Write, FileShare.None, 81920, useAsync: true);

        var buffer = new byte[81920];
        long totalRead = 0;
        int read;

        while ((read = await contentStream.ReadAsync(buffer, ct)) > 0)
        {
            await fileStream.WriteAsync(buffer.AsMemory(0, read), ct);
            totalRead += read;
            progress?.Report(new UpdateDownloadProgress { BytesReceived = totalRead, TotalBytes = totalBytes });
        }

        return destination;
    }

    public void LaunchInstallerAndExit(string installerPath)
    {
        Process.Start(new ProcessStartInfo(installerPath) { UseShellExecute = true });

        // A normal shutdown, not Environment.Exit: that skipped App.OnExit, so a
        // running FrameBoost engine kept its overlay up with no app left to close
        // it, and Game Boost never gave background processes their priority back.
        System.Windows.Application.Current.Dispatcher.Invoke(() => System.Windows.Application.Current.Shutdown());
    }

    private static bool TryCompareVersions(string a, string b, out int comparison)
    {
        comparison = 0;
        // Release tags occasionally carry a suffix like "-beta"; keep only the numeric part.
        var aNumeric = new string(a.TakeWhile(c => char.IsDigit(c) || c == '.').ToArray());
        var bNumeric = new string(b.TakeWhile(c => char.IsDigit(c) || c == '.').ToArray());

        if (!Version.TryParse(aNumeric, out var versionA) || !Version.TryParse(bNumeric, out var versionB))
            return false;

        comparison = versionA.CompareTo(versionB);
        return true;
    }

    private static HttpClient CreateHttpClient()
    {
        var client = new HttpClient { Timeout = TimeSpan.FromSeconds(15) };
        client.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue("ResetFpsBooster", AppVersionInfo.Current));
        client.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue("application/vnd.github+json"));
        return client;
    }
}
