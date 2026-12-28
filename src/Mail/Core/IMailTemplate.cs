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

    /// <summary>Someone waits for it: it goes first, and has a part of the day's budget to itself.</summary>
    bool IsUrgent => false;

    /// <summary>
    /// For a mail that is worth nothing after this long, or once a newer one of its kind is queued to
    /// the same address: it is then not sent. Null for one that is always worth sending.
    /// </summary>
    TimeSpan? Lifetime => null;

    RenderedMail Render(string payload);
}
