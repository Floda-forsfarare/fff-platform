using System.Security.Cryptography;
using System.Text;
using Fff.Platform.Shared;
using Microsoft.AspNetCore.Identity;

namespace Fff.Platform.Accounts.Core;

/// <summary>Signs in with a mailed code, which the first time makes the account, or with a password.</summary>
public sealed class SignIn(UserManager<Account> accounts, AccessRules access, LoginCodes codes, AttemptLimits limits, TimeProvider time, AccountsTelemetry telemetry)
{
    private static readonly Failure WrongCode = new(FailureKind.Invalid, "wrong_code", "Koden stämmer inte eller har gått ut. Prova igen, eller be om en ny kod.");

    // One answer for a wrong password, no password, no account and too many tries.
    private static readonly Failure WrongPassword = new(FailureKind.Invalid, "wrong_password", "Adressen eller lösenordet stämmer inte. Du kan också logga in med en kod via mejl.");

    // Of nothing anyone knows, to spend the same time on an address without a password.
    private static readonly string OtherHash = new PasswordHasher<Account>().HashPassword(new Account(), Guid.NewGuid().ToString());

    public async Task<Result<Account>> WithCodeAsync(string? address, string? code, CancellationToken cancellationToken)
    {
        var email = Email.Parse(address?.ToLowerInvariant());
        var digits = string.Concat((code ?? "").Where(char.IsAsciiDigit));
        if (email is null || !await codes.UseAsync(email.Address, digits, cancellationToken)
            || await access.OfAsync(email.Address, cancellationToken) is null)
        {
            telemetry.Login("wrong_code");
            return WrongCode;
        }
        return await FinishAsync(await accounts.FindByEmailAsync(email.Address), email, WrongCode);
    }

    public async Task<Result<Account>> WithPasswordAsync(string? address, string? password, CancellationToken cancellationToken)
    {
        var email = Email.Parse(address?.ToLowerInvariant());
        var account = email is null ? null : await accounts.FindByEmailAsync(email.Address);
        // Counted for every address, with an account or not: the count is a write, and its time must not tell them apart.
        var counted = email is null ? null : account ?? new Account { Id = new Guid(SHA256.HashData(Encoding.UTF8.GetBytes(email.Address)).AsSpan(0, 16)) };
        var mayTry = counted is not null && await limits.TakePasswordAsync(counted, cancellationToken) && account?.PasswordHash is not null;
        var isRight = accounts.PasswordHasher.VerifyHashedPassword(account ?? new Account(), mayTry ? account!.PasswordHash! : OtherHash, password ?? "") is not PasswordVerificationResult.Failed;
        if (!mayTry || !isRight || await access.OfAsync(email!.Address, cancellationToken) is null)
        {
            telemetry.Login("wrong_password");
            return WrongPassword;
        }
        await limits.ClearPasswordAsync(account!, cancellationToken);
        return await FinishAsync(account, email, WrongPassword);
    }

    private async Task<Result<Account>> FinishAsync(Account? existing, Email email, Failure refusal)
    {
        // Identity takes some letters as the same, such as "s" and "ſ". Only the very address was shown.
        if (existing is not null && existing.Email != email.Address)
        {
            telemetry.Login("lookalike_address");
            return refusal;
        }
        var account = existing ?? Account.New(email.Address);
        account.LastSignInAt = time.GetUtcNow();
        (existing is null ? await accounts.CreateAsync(account) : await accounts.UpdateAsync(account)).ThrowIfFailed();
        telemetry.Login("signed_in");
        return account;
    }
}
