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
