namespace Fff.Platform.Mail.Core;

public sealed record RenderedMail(string Subject, string Text, string Html)
{
    public override string ToString() => nameof(RenderedMail);
}

/// <summary>
/// What a slice's mail says, from its stored payload at every attempt: a retry sends the same
/// request, which is what the provider's idempotency key needs.
/// </summary>
public interface IMailTemplate
{
    string Name { get; }

    RenderedMail Render(string payload);
}
