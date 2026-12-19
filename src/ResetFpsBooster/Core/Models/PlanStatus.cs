namespace ResetFpsBooster.Core.Models;

/// The paid tier of the signed-in user, from the server's plan_status().
/// Ultimate includes everything in premium.
public enum Plan { Free, Premium, Ultimate }

/// Legacy: premium bought before ultimate existed. Those buyers keep 3x to 5x,
/// which premium included when they paid (see migration 0017).
/// Lifetime: the plan does not expire - offered the cheaper lifetime upgrade.
public sealed record PlanStatus(Plan Plan, bool Legacy, bool Lifetime, DateTimeOffset? Until)
{
    public static readonly PlanStatus Free = new(Plan.Free, false, false, null);

    public bool IsPremium => Plan != Plan.Free;
    public bool IsUltimate => Plan == Plan.Ultimate;

    /// The highest fixed FrameBoost mode this plan may start: ultimate up to
    /// 10x, legacy premium up to 5x, premium 2x.
    public int MaxFactor => IsUltimate ? 10 : Legacy ? 5 : IsPremium ? 2 : 0;

    /// FrameBoost Auto is ultimate only.
    public bool AllowsAuto => IsUltimate;
}
