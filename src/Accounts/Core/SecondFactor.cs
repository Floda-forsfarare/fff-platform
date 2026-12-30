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
public sealed class SecondFactor(PlatformDbContext db, UserManager<Account> accounts, IUserStore<Account> store, AttemptLimits limits, AccountsTelemetry telemetry)
{
    private const int RecoveryCodeCount = 8;
    private const string App = "Floda Forsfarare";
    private const string Pending = "pending";
    private const string PendingKey = "authenticator_key";
    private static readonly Failure WrongCode = new(FailureKind.Invalid, "wrong_code", "Koden stämmer inte. Vänta på nästa kod i appen och prova igen.");
    private static readonly Failure TooMany = new(FailureKind.TooMany, "too_many_attempts", "För många försök. Vänta minst en timme och försök igen.");
    private static readonly Failure NotNow = new(FailureKind.Refused, "not_allowed", "Du har inte behörighet till det här.");

    /// <summary>Makes a new key, to scan with the app. An old one works until the new one is confirmed.</summary>
    public async Task<Result<AuthenticatorSetup>> StartAsync(Account account, SecondFactorState state, ShownProof proof)
    {
        if (state is not (SecondFactorState.SetUp or SecondFactorState.Done))
            return NotNow;
        if (!IsEnough(proof, state))
            return ShownProof.SignInAgain;
        // TwoFactorEnabled is left as it is: an abandoned change must not open a new first setup.
        var key = accounts.GenerateNewAuthenticatorKey();
        (await accounts.SetAuthenticationTokenAsync(account, Pending, PendingKey, key)).ThrowIfFailed();
        return new AuthenticatorSetup(key, $"otpauth://totp/{Uri.EscapeDataString(App)}:{Uri.EscapeDataString(account.Email!)}?secret={key}&issuer={Uri.EscapeDataString(App)}&digits=6");
    }

    /// <summary>Shows that the app works, and gives codes for the day it is lost.</summary>
    public async Task<Result<RecoveryCodes>> ConfirmAsync(Account account, SecondFactorState state, ShownProof proof, string? code, CancellationToken cancellationToken)
    {
        if (state is not (SecondFactorState.SetUp or SecondFactorState.Done))
            return NotNow;
        if (!IsEnough(proof, state))
            return ShownProof.SignInAgain;
        if (!await limits.TakeSecondFactorAsync(account, cancellationToken))
            return TooMany;
        // Put in place to be checked, and saved only with a right code.
        if (await accounts.GetAuthenticationTokenAsync(account, Pending, PendingKey) is { } key)
            await ((IUserAuthenticatorKeyStore<Account>)store).SetAuthenticatorKeyAsync(account, key, cancellationToken);
        if (!await IsRightAsync(account, code, cancellationToken))
            return WrongCode;
        // All or nothing: a new app with the old recovery codes and sessions would be a way past it.
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        (await accounts.RemoveAuthenticationTokenAsync(account, Pending, PendingKey)).ThrowIfFailed();
        await limits.ClearSecondFactorAsync(account, cancellationToken);
        (await accounts.SetTwoFactorEnabledAsync(account, true)).ThrowIfFailed();
        var codes = await accounts.GenerateNewTwoFactorRecoveryCodesAsync(account, RecoveryCodeCount);
        await transaction.CommitAsync(cancellationToken);
        telemetry.Login("second_factor_set_up");
        return new RecoveryCodes([.. codes!]);
    }

    /// <summary>
    /// A code from the app, or one of the recovery codes, which works once. The last one gives new ones,
    /// or whoever has lost the app would have no way back. Empty when there are none to show.
    /// </summary>
    public async Task<Result<RecoveryCodes>> EnterAsync(Account account, SecondFactorState state, string? code, CancellationToken cancellationToken)
    {
        if (state is not SecondFactorState.EnterCode)
            return NotNow;
        if (!await limits.TakeSecondFactorAsync(account, cancellationToken))
        {
            telemetry.Login("second_factor_locked");
            return TooMany;
        }
        // Together, so that the last code is never spent without the new ones.
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        IEnumerable<string>? newCodes = [];
        if (!await IsRightAsync(account, code, cancellationToken))
        {
            if (string.IsNullOrWhiteSpace(code) || !(await accounts.RedeemTwoFactorRecoveryCodeAsync(account, code.Trim().ToUpperInvariant())).Succeeded)
            {
                telemetry.Login("wrong_second_factor");
                return WrongCode;
            }
            if (await accounts.CountRecoveryCodesAsync(account) == 0)
                newCodes = await accounts.GenerateNewTwoFactorRecoveryCodesAsync(account, RecoveryCodeCount);
        }
        await limits.ClearSecondFactorAsync(account, cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        telemetry.Login("second_factor_done");
        return new RecoveryCodes([.. newCodes!]);
    }

    private static bool IsEnough(ShownProof proof, SecondFactorState state) => state is SecondFactorState.SetUp ? proof.IsFreshCode : proof.IsFresh;

    private async Task<bool> IsRightAsync(Account account, string? code, CancellationToken cancellationToken)
    {
        var digits = string.Concat((code ?? "").Where(char.IsAsciiDigit));
        // Exactly six: Identity reads a number, so "0123456" would be "123456" once more.
        return digits.Length == 6 && await accounts.VerifyTwoFactorTokenAsync(account, TokenOptions.DefaultAuthenticatorProvider, digits)
            && await limits.UseUpAppCodeAsync(account, digits, cancellationToken);
    }
}
