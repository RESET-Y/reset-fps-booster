namespace ResetFpsBooster.Services;

public interface IAuthService
{
    /// The signed-in user's e-mail, or null when signed out.
    string? CurrentEmail { get; }

    /// The signed-in user's id, or null. Passed to the checkout so the payment
    /// webhook can tell whose purchase it is.
    string? CurrentUserId { get; }
    bool IsSignedIn { get; }

    /// Raised whenever the sign-in state changes, so views can follow it.
    event EventHandler? SignInStateChanged;

    /// Restores a stored session at start-up, refreshing it if needed. Quiet on
    /// failure: an expired or revoked session simply means signed out.
    Task RestoreAsync(CancellationToken ct = default);

    /// Returns null on success, or a message fit to show the user.
    Task<string?> SignInAsync(string email, string password, CancellationToken ct = default);

    /// Returns null on success, or a message fit to show the user. Supabase may
    /// require the address to be confirmed before the first sign-in; the message
    /// says so when it does.
    Task<string?> SignUpAsync(string email, string password, CancellationToken ct = default);

    Task SignOutAsync(CancellationToken ct = default);

    // ---- Discord ------------------------------------------------------------

    /// Signs in through Discord in the browser. Returns null on success, or a
    /// message fit to show the user.
    Task<string?> SignInWithDiscordAsync(CancellationToken ct = default);

    /// Links Discord to the account that is signed in now, so the premium role
    /// on the RESET server can follow it. Null on success, or a message.
    Task<string?> LinkDiscordAsync(CancellationToken ct = default);

    /// The linked Discord name, or null when none is linked or on any error.
    Task<string?> LinkedDiscordNameAsync(CancellationToken ct = default);

    /// Asks the server to set this user's Discord premium role to match their
    /// premium. Quiet on failure; the hourly sync catches up.
    Task SyncDiscordRoleAsync(CancellationToken ct = default);

    /// Asks the server - not a local flag - whether this user holds premium.
    /// False when signed out, offline, or on any error: premium is never
    /// assumed.
    Task<bool> IsPremiumAsync(CancellationToken ct = default);

    /// The tier: free, premium (legacy or not) or ultimate. Free when signed
    /// out, offline or on any error - a paid tier is never assumed.
    Task<Core.Models.PlanStatus> PlanStatusAsync(CancellationToken ct = default);

    // ---- manager role and free-premium codes ------------------------------
    // Every one of these is decided by a database function that checks the
    // caller itself. The app asking is a convenience; the server deciding is
    // the security.

    /// False when signed out, offline or on any error - never assumed.
    Task<bool> IsManagerAsync(CancellationToken ct = default);

    /// How long premium lasts, from the server. Until is null for premium
    /// without an end; Active false means none at all, or the call failed.
    Task<(bool Active, DateTimeOffset? Until)> PremiumStatusAsync(CancellationToken ct = default);

    /// Returns the server's status word: ok, not_found, inactive, used_up,
    /// already_redeemed - or "error" when the call itself failed.
    Task<string> RedeemCodeAsync(string code, CancellationToken ct = default);

    /// Manager only. durationDays null = does not expire. Returns the new code,
    /// or null when the server refused or could not be reached.
    /// ultimate false creates a premium code exactly as before.
    Task<string?> CreateCodeAsync(int? durationDays, int maxUses, string? note, bool ultimate = false, CancellationToken ct = default);

    /// Manager only; empty for anyone else.
    Task<IReadOnlyList<ResetFpsBooster.Core.Models.PremiumCode>> ListCodesAsync(CancellationToken ct = default);

    Task<bool> SetCodeActiveAsync(string code, bool active, CancellationToken ct = default);
}
