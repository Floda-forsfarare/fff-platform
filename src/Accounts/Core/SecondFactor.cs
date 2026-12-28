using Fff.Platform.Shared;
using Microsoft.AspNetCore.Identity;

namespace Fff.Platform.Accounts.Core;

public enum SecondFactorState
{
    /// <summary>Only the board needs one.</summary>
    NotNeeded,
    /// <summary>The account has none yet.</summary>
    SetUp,
    EnterCode,
    Done,
}

public sealed record AuthenticatorSetup(string Key, string Uri)
{
    public override string ToString() => nameof(AuthenticatorSetup);
}

public sealed record RecoveryCodes(IReadOnlyList<string> Codes)
{
    public override string ToString() => nameof(RecoveryCodes);
}

/// <summary>
/// The code from an app that the board adds to its login. Until it is given the account has only a
/// member's rights. Every change ends the account's sessions: the caller starts the current one anew.
/// </summary>
public sealed class SecondFactor(UserManager<Account> accounts, IUserStore<Account> store, AttemptLimits limits, AccountsTelemetry telemetry)
{
    private const int RecoveryCodeCount = 8;
    private const string App = "Floda Forsfarare";
    private const string Pending = "pending";
    private const string PendingKey = "authenticator_key";
    private static readonly Failure WrongCode = new(FailureKind.Invalid, "wrong_code", "Koden stämmer inte. Vänta på nästa kod i appen och prova igen.");
    private static readonly Failure TooMany = new(FailureKind.TooMany, "too_many_attempts", "För många försök. Vänta en timme och försök igen.");
    private static readonly Failure NotNow = new(FailureKind.Refused, "not_allowed", "Du har inte behörighet till det här.");

    /// <summary>Makes a new key, to scan with the app. An old one works until the new one is confirmed.</summary>
    public async Task<Result<AuthenticatorSetup>> StartAsync(Account account, SecondFactorState state, TimeSpan sinceSignIn)
    {
        if (state is not (SecondFactorState.SetUp or SecondFactorState.Done))
            return NotNow;
        if (sinceSignIn > SetPassword.RecentSignIn)
            return SetPassword.SignInAgain;
        // TwoFactorEnabled is left as it is: an abandoned change must not open a new first setup.
        var key = accounts.GenerateNewAuthenticatorKey();
        (await accounts.SetAuthenticationTokenAsync(account, Pending, PendingKey, key)).ThrowIfFailed();
        return new AuthenticatorSetup(key, $"otpauth://totp/{Uri.EscapeDataString(App)}:{Uri.EscapeDataString(account.Email!)}?secret={key}&issuer={Uri.EscapeDataString(App)}&digits=6");
    }

    /// <summary>Shows that the app works, and gives codes for the day it is lost.</summary>
    public async Task<Result<RecoveryCodes>> ConfirmAsync(Account account, SecondFactorState state, TimeSpan sinceSignIn, string? code, CancellationToken cancellationToken)
    {
        if (state is not (SecondFactorState.SetUp or SecondFactorState.Done))
            return NotNow;
        if (sinceSignIn > SetPassword.RecentSignIn)
            return SetPassword.SignInAgain;
        if (!await limits.TakeSecondFactorAsync(account, cancellationToken))
            return TooMany;
        // Put in place to be checked, and saved only with a right code.
        if (await accounts.GetAuthenticationTokenAsync(account, Pending, PendingKey) is { } key)
            await ((IUserAuthenticatorKeyStore<Account>)store).SetAuthenticatorKeyAsync(account, key, cancellationToken);
        if (!await IsRightAsync(account, code))
            return WrongCode;
        (await accounts.RemoveAuthenticationTokenAsync(account, Pending, PendingKey)).ThrowIfFailed();
        await limits.ClearSecondFactorAsync(account, cancellationToken);
        (await accounts.SetTwoFactorEnabledAsync(account, true)).ThrowIfFailed();
        var codes = await accounts.GenerateNewTwoFactorRecoveryCodesAsync(account, RecoveryCodeCount);
        telemetry.Login("second_factor_set_up");
        return new RecoveryCodes([.. codes!]);
    }

    /// <summary>A code from the app, or one of the recovery codes, which works once.</summary>
    public async Task<Failure?> EnterAsync(Account account, SecondFactorState state, string? code, CancellationToken cancellationToken)
    {
        if (state is not SecondFactorState.EnterCode)
            return NotNow;
        if (!await limits.TakeSecondFactorAsync(account, cancellationToken))
        {
            telemetry.Login("second_factor_locked");
            return TooMany;
        }
        if (!await IsRightAsync(account, code) && !(await accounts.RedeemTwoFactorRecoveryCodeAsync(account, (code ?? "").Trim().ToUpperInvariant())).Succeeded)
        {
            telemetry.Login("wrong_second_factor");
            return WrongCode;
        }
        await limits.ClearSecondFactorAsync(account, cancellationToken);
        telemetry.Login("second_factor_done");
        return null;
    }

    private Task<bool> IsRightAsync(Account account, string? code) =>
        accounts.VerifyTwoFactorTokenAsync(account, TokenOptions.DefaultAuthenticatorProvider, string.Concat((code ?? "").Where(char.IsAsciiDigit)));
}
