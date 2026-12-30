namespace Fff.Platform.Mail.Core;

/// <summary>A picture inside the mail, shown in its HTML as cid:&lt;ContentId&gt;.</summary>
public sealed record InlineImage(string ContentId, string FileName, string ContentType, byte[] Content);

public sealed record RenderedMail(string Subject, string Text, string Html, params IReadOnlyList<InlineImage> Images)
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
