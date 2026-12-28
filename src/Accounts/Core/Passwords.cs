using Fff.Platform.Shared;
using Microsoft.AspNetCore.Identity;

namespace Fff.Platform.Accounts.Core;

/// <summary>Refuses what a guesser tries first. The length does the rest of the work.</summary>
public sealed class CommonPasswords : IPasswordValidator<Account>
{
    // Words that long common passwords are built of, and the ones near this club.
    private static readonly string[] Words =
    [
        "password", "passw0rd", "lösenord", "losenord", "hemligt", "sommar", "vinter", "qwerty", "qwertz", "asdfgh", "zxcvbn", "1q2w3e", "iloveyou",
        "letmein", "welcome", "välkommen", "administrator", "admin", "dragon", "football", "fotboll", "sunshine", "princess", "abc", "floda", "forsfarare", "kanot", "kajak", "paddla",
    ];

    public Task<IdentityResult> ValidateAsync(UserManager<Account> manager, Account user, string? password) =>
        Task.FromResult(IsCommon(password ?? "", user.Email ?? "") ? IdentityResult.Failed(new IdentityError { Code = "PasswordIsCommon" }) : IdentityResult.Success);

    /// <summary>What is left when known words, the address, digits in a row and repeats are taken away must be something.</summary>
    public static bool IsCommon(string password, string address)
    {
        var rest = password.ToLowerInvariant();
        foreach (var word in Words.Concat(address.ToLowerInvariant().Split('@', '.', '-', '_', '+').Where(part => part.Length >= 3)).OrderByDescending(word => word.Length))
            rest = rest.Replace(word, "", StringComparison.Ordinal);
        // A character that repeats or follows the one before adds nothing: "1111", "12345", "abcdef".
        var added = rest.Where((c, i) => char.IsLetter(c) && (i == 0 || Math.Abs(c - rest[i - 1]) > 1)).Distinct().Count();
        return added < 4;
    }
}

/// <summary>Sets a password, or changes one. Whoever forgot theirs signs in with a code and sets a new one.</summary>
public sealed class SetPassword(UserManager<Account> accounts, AccountsTelemetry telemetry)
{
    public static readonly TimeSpan RecentSignIn = TimeSpan.FromMinutes(10);
    public static readonly Failure SignInAgain = new(FailureKind.Refused, "sign_in_again", "Logga in på nytt för att ändra hur du loggar in.");

    /// <summary>Ends every session of the account: the caller starts the current one anew.</summary>
    public async Task<Failure?> RunAsync(Account account, string? password, TimeSpan sinceSignIn)
    {
        // An open session on a borrowed computer must not be enough to take over the account.
        if (sinceSignIn > RecentSignIn)
            return SignInAgain;

        foreach (var validator in accounts.PasswordValidators)
        {
            var valid = await validator.ValidateAsync(accounts, account, password);
            if (!valid.Succeeded)
                return new(FailureKind.Invalid, "weak_password", valid.Errors.Any(error => error.Code == nameof(IdentityErrorDescriber.PasswordTooShort))
                    ? $"Lösenordet behöver vara minst {accounts.Options.Password.RequiredLength} tecken."
                    : "Lösenordet är för lätt att gissa. Välj ett annat, till exempel fyra ord som inte hör ihop.");
        }
        account.PasswordHash = accounts.PasswordHasher.HashPassword(account, password!);
        (await accounts.UpdateSecurityStampAsync(account)).ThrowIfFailed();
        telemetry.PasswordSet();
        return null;
    }
}

public static class IdentityResults
{
    public static void ThrowIfFailed(this IdentityResult result)
    {
        if (!result.Succeeded)
            throw new InvalidOperationException($"The account could not be saved: {string.Join(", ", result.Errors.Select(error => error.Code))}");
    }
}
