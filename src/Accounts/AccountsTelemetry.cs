using System.Diagnostics.Metrics;
using Microsoft.Extensions.Diagnostics.Metrics;

namespace Fff.Platform.Accounts;

/// <summary>Counts and outcomes only: a log must not tell who signs in, or who tried.</summary>
public sealed partial class AccountsTelemetry(ILogger<AccountsTelemetry> logger, IMeterFactory meters)
{
    private readonly Logins _logins = AccountsMetrics.CreateLogins(meters.Create("fff.accounts"));

    public void Login(string outcome)
    {
        _logins.Add(1, outcome);
        LogLogin(outcome);
    }

    /// <summary>Only the type of the fault: its message may hold what the visitor's address bar did.</summary>
    public void GoogleFailed(Exception? failure)
    {
        _logins.Add(1, "google_failed");
        LogGoogleFailed(failure?.GetType().Name, failure?.InnerException?.GetType().Name);
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Sign-in with Google failed: {Failure} {Cause}. When it fails for everyone, check the client's settings")]
    private partial void LogGoogleFailed(string? failure, string? cause);

    [LoggerMessage(Level = LogLevel.Information, Message = "A password was set")]
    public partial void PasswordSet();

    [LoggerMessage(Level = LogLevel.Information, Message = "Login: {Outcome}")]
    private partial void LogLogin(string outcome);
}

internal static partial class AccountsMetrics
{
    [Counter("outcome", Name = "fff.accounts.logins")]
    internal static partial Logins CreateLogins(Meter meter);
}
