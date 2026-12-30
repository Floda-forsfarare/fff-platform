using Fff.Platform.Shared;
using Microsoft.AspNetCore.Identity;

namespace Fff.Platform.Accounts.Core;

/// <summary>Signs in with a mailed code. The first time makes the account.</summary>
public sealed class SignIn(UserManager<Account> accounts, AccessRules access, LoginCodes codes, TimeProvider time, AccountsTelemetry telemetry)
{
    private static readonly Failure WrongCode = new(FailureKind.Invalid, "wrong_code", "Koden stämmer inte eller har gått ut. Prova igen, eller be om en ny kod.");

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

        var account = await accounts.FindByEmailAsync(email.Address);
        // Identity takes some letters as the same, such as "s" and "ſ". Only the very address was shown.
        if (account is not null && account.Email != email.Address)
        {
            telemetry.Login("wrong_code");
            return WrongCode;
        }
        var isNew = account is null;
        account ??= Account.New(email.Address);
        account.LastSignInAt = time.GetUtcNow();
        var saved = isNew ? await accounts.CreateAsync(account) : await accounts.UpdateAsync(account);
        if (!saved.Succeeded)
            throw new InvalidOperationException($"The account could not be saved: {string.Join(", ", saved.Errors.Select(error => error.Code))}");
        telemetry.Login("signed_in");
        return account;
    }
}
