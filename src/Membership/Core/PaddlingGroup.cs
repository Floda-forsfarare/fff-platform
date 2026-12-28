namespace Fff.Platform.Membership.Core;

/// <summary>The club's paddling groups: the code the form sends, and the name the board reads.</summary>
public static class PaddlingGroup
{
    private static readonly Dictionary<string, string> Names = new()
    {
        ["fors"] = "Fors",
        ["strommare"] = "Strömmare",
        ["vagare"] = "Vågare",
        ["forsare"] = "Forsare",
        ["kanotslalom"] = "Kanotslalom",
        ["langfard"] = "Långfärd",
        ["freestyle"] = "Freestyle",
        ["multisport"] = "Multisport",
    };

    public static bool Exists(string? code) => code is not null && Names.ContainsKey(code);

    /// <summary>A code that is no longer offered stays as it is.</summary>
    public static string NameOf(string code) => Names.GetValueOrDefault(code, code);
}
