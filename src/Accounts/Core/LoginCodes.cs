using System.Security.Cryptography;
using System.Text;
using Fff.Platform.Shared;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;

namespace Fff.Platform.Accounts.Core;

/// <summary>
/// Makes and checks the codes. Six digits are few enough to guess, so what keeps them safe is the
/// limits, which the database counts: five tries a code and five codes an hour for an address.
/// </summary>
public sealed class LoginCodes(PlatformDbContext db, CodeProtector protector, TimeProvider time)
{
    /// <summary>Saves a new code for the address, protected. Null when it has had its codes for the hour.</summary>
    public async Task<string?> NewAsync(string address, CancellationToken cancellationToken)
    {
        var now = time.GetUtcNow();
        var code = protector.Protect(RandomNumberGenerator.GetInt32(1_000_000).ToString("D6"));
        var saved = await db.Database.ExecuteSqlAsync($"""
            insert into login_code (address, protected_code, expires_at, attempts, requests, hour_ends_at)
            values ({address}, {code}, {now + LoginCode.Lifetime}, 0, 1, {now.AddHours(1)})
            on conflict (address) do update set protected_code = excluded.protected_code, expires_at = excluded.expires_at, attempts = 0,
              requests = case when login_code.hour_ends_at <= {now} then 1 else login_code.requests + 1 end,
              hour_ends_at = case when login_code.hour_ends_at <= {now} then excluded.hour_ends_at else login_code.hour_ends_at end
            where login_code.hour_ends_at <= {now} or login_code.requests < {LoginCode.MaxPerHour}
            """, cancellationToken);
        return saved == 1 ? code : null;
    }

    /// <summary>True once for the right code.</summary>
    public async Task<bool> UseAsync(string address, string code, CancellationToken cancellationToken)
    {
        var now = time.GetUtcNow();
        // Counted before it is compared, in one statement, so many at once get no more tries.
        var tried = await db.Set<LoginCode>().FromSql($"""
            update login_code set attempts = attempts + 1
            where address = {address} and expires_at > {now} and attempts < {LoginCode.MaxAttempts}
            returning *
            """).AsNoTracking().ToListAsync(cancellationToken);
        if (tried is not [var current] || protector.Unprotect(current.ProtectedCode) is not { } right
            || !CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(right), Encoding.UTF8.GetBytes(code)))
            return false;
        // Expired and not deleted: the hour's count must outlive the code.
        return await db.Database.ExecuteSqlAsync($"""
            update login_code set expires_at = {now} where address = {address} and protected_code = {current.ProtectedCode} and expires_at > {now}
            """, cancellationToken) == 1;
    }
}

/// <summary>Keeps a code unreadable in the database, where it also waits in the mail queue.</summary>
public sealed class CodeProtector(IDataProtectionProvider provider)
{
    private readonly IDataProtector _protector = provider.CreateProtector("login-code");

    public string Protect(string code) => _protector.Protect(code);

    /// <summary>Null when it was made with keys that are gone.</summary>
    public string? Unprotect(string text)
    {
        try
        {
            return _protector.Unprotect(text);
        }
        catch (CryptographicException)
        {
            return null;
        }
    }
}
