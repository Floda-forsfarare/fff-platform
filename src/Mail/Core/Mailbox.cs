using System.Text.Json;
using System.Text.Json.Serialization.Metadata;
using Fff.Platform.Shared;

namespace Fff.Platform.Mail.Core;

/// <summary>How the other slices send mail.</summary>
public interface IMailbox
{
    /// <summary>Queues a mail in the caller's DbContext: the caller's save keeps both or neither.</summary>
    void Queue<T>(Email to, string template, T payload, JsonTypeInfo<T> type);

    /// <summary>Sends what is due without waiting for the hourly job. Never throws: the job sends what is left.</summary>
    Task SendDueAsync();
}

public sealed class Mailbox(PlatformDbContext db, SendDueMail sendDueMail, TimeProvider time, MailTelemetry telemetry) : IMailbox
{
    public void Queue<T>(Email to, string template, T payload, JsonTypeInfo<T> type) =>
        db.Add(OutboxMail.New(to.Address, template, JsonSerializer.Serialize(payload, type), time.GetUtcNow()));

    public async Task SendDueAsync()
    {
        try
        {
            // Not the caller's token: a visitor who leaves must not cut a mail off half way.
            await sendDueMail.RunAsync(CancellationToken.None);
        }
        catch (Exception exception)
        {
            telemetry.SendingFailed(exception);
        }
    }
}
