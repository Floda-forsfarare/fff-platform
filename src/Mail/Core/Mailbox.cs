using System.Text.Json;
using System.Text.Json.Serialization.Metadata;
using Fff.Platform.Shared;

namespace Fff.Platform.Mail.Core;

/// <summary>How the other slices send mail.</summary>
public interface IMailbox
{
    /// <summary>Queues a mail in the caller's DbContext: the caller's save keeps both or neither.</summary>
    void Queue<T>(Email to, string template, T payload, JsonTypeInfo<T> type);

    /// <summary>
    /// Sends what is due without waiting for the hourly job, for ten seconds at most since a visitor
    /// waits. Never throws: the job sends what is left.
    /// </summary>
    Task SendDueAsync();
}

public sealed class Mailbox(PlatformDbContext db, IServiceScopeFactory scopes, TimeProvider time, MailTelemetry telemetry) : IMailbox
{
    private static readonly TimeSpan Deadline = TimeSpan.FromSeconds(10);

    public void Queue<T>(Email to, string template, T payload, JsonTypeInfo<T> type) =>
        db.Add(OutboxMail.New(to.Address, template, JsonSerializer.Serialize(payload, type), time.GetUtcNow()));

    public async Task SendDueAsync()
    {
        // Not the caller's token: a visitor who leaves must not cut a mail off half way.
        using var deadline = new CancellationTokenSource(Deadline);
        try
        {
            // A DbContext of its own: the caller's still holds the mail as it was when queued.
            await using var scope = scopes.CreateAsyncScope();
            await scope.ServiceProvider.GetRequiredService<SendDueMail>().RunAsync(deadline.Token);
        }
        catch (OperationCanceledException) when (deadline.IsCancellationRequested)
        {
            telemetry.CutShort();
        }
        catch (Exception exception)
        {
            telemetry.SendingFailed(exception);
        }
    }
}
