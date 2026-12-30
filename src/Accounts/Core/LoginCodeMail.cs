using System.Text.Json;
using Fff.Platform.Mail.Core;

namespace Fff.Platform.Accounts.Core;

public sealed record LoginCodePayload(string ProtectedCode);

public sealed class LoginCodeMail(CodeProtector protector) : IMailTemplate
{
    public const string TemplateName = "login-code";

    public string Name => TemplateName;
    public bool IsUrgent => true;
    public TimeSpan? Lifetime => LoginCode.Lifetime;

    public RenderedMail Render(string payload)
    {
        var code = protector.Unprotect(JsonSerializer.Deserialize(payload, AccountsJson.Default.LoginCodePayload)!.ProtectedCode)
            ?? throw new InvalidOperationException("The code can no longer be read");
        // The code is not in the subject: that is shown on a locked phone.
        const string subject = "Din kod för att logga in hos Floda Forsfarare";
        var text = $"Koden är {code}. Den gäller i tio minuter från att du bad om den.";
        const string warning = "Har du inte försökt logga in? Då kan du strunta i det här mejlet. Ge aldrig koden till någon annan, inte heller till någon i styrelsen.";
        return new(subject, $"{text}\n\n{warning}",
            ClubLayout.Page(subject, "Logga in", ClubLayout.Paragraph(text), ClubLayout.Paragraph(warning)), ClubLayout.Logo);
    }
}
