using System.Threading.RateLimiting;
using Fff.Platform.Shared;

namespace Fff.Platform.Membership.Core;

/// <summary>
/// Ten a minute per email address, beside the limit per visitor: a script that changes its own
/// address still meets this one.
/// </summary>
public sealed class SignupAttempts : IDisposable
{
    public static Failure Refusal { get; } = new(FailureKind.TooMany, "too_many_attempts", "För många anmälningsförsök. Vänta en stund och försök igen.");

    private readonly PartitionedRateLimiter<string> _limiter = PartitionedRateLimiter.Create<string, string>(address =>
        RateLimitPartition.GetFixedWindowLimiter(address, _ => new FixedWindowRateLimiterOptions { PermitLimit = 10, Window = TimeSpan.FromMinutes(1) }));

    public bool Allows(Email email)
    {
        using var lease = _limiter.AttemptAcquire(email.Address.ToLowerInvariant());
        return lease.IsAcquired;
    }

    public void Dispose() => _limiter.Dispose();
}
