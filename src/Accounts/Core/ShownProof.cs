namespace Fff.Platform.Accounts.Core;

public enum SignInMethod
{
    Code,
    Password,
    /// <summary>Another service vouched for the address. It may only have reused its own open session.</summary>
    OtherService,
}

/// <summary>What the visitor showed to sign in, and how long ago. Changing how one signs in asks more than an open session.</summary>
public sealed record ShownProof(SignInMethod By, TimeSpan Age)
{
    private static readonly TimeSpan Fresh = TimeSpan.FromMinutes(10);

    /// <summary>An open session on a borrowed computer must not be enough to take over the account.</summary>
    public bool IsFresh => Age <= Fresh && By is not SignInMethod.OtherService;

    /// <summary>The first second factor gives the board's rights, so a password alone must not be enough.</summary>
    public bool IsFreshCode => IsFresh && By is SignInMethod.Code;

    public static readonly Shared.Failure SignInAgain = new(Shared.FailureKind.Refused, "sign_in_again", "Logga in på nytt med en kod via mejl för att ändra hur du loggar in.");
}
