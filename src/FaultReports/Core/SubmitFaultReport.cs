using Fff.Platform.Mail.Core;
using Fff.Platform.Shared;
using Microsoft.Extensions.Options;

namespace Fff.Platform.FaultReports.Core;

public sealed class SubmitFaultReport(
    PlatformDbContext db, ICaptcha captcha, IPhotoStore photos, IFaultReportSheet sheet, IMailbox mailbox,
    IOptions<FaultReportOptions> options, IOptions<SiteOptions> site, TimeProvider time, FaultReportsTelemetry telemetry)
{
    /// <summary>Returns the report's reference.</summary>
    public async Task<Result<string>> RunAsync(FaultReportForm form, string? captchaToken, string visitorAddress, CancellationToken cancellationToken)
    {
        // Before the robot check, which takes each token once: a refused photo then needs no new one.
        List<(Photo Photo, string Type)> typed = [];
        foreach (var photo in form.Photos)
        {
            if (await photo.TypeAsync(cancellationToken) is not { } type)
                return new Failure(FailureKind.Invalid, "photo_type", "Bilderna kan vara JPEG, PNG eller WebP.");
            typed.Add((photo, type));
        }

        if (!await captcha.PassesAsync(captchaToken, visitorAddress, cancellationToken))
        {
            telemetry.CaptchaRefused();
            return new Failure(FailureKind.Refused, "captcha", "Robotkontrollen gick inte igenom. Ladda om sidan och försök igen.");
        }

        List<string> urls = [];
        foreach (var (photo, type) in typed)
        {
            var key = Guid.NewGuid().ToString();
            await using var content = photo.Open();
            await photos.PutAsync(key, content, type, cancellationToken);
            urls.Add($"{site.Value.ApiUrl.TrimEnd('/')}/api/reports/photos/{key}");
        }

        var report = FaultReport.New(form, urls, time.GetUtcNow());
        db.Add(report);
        mailbox.Queue(options.Value.NotifyAddress, FaultReportMail.TemplateName, FaultReportMail.PayloadOf(report), FaultReportsJson.Default.FaultReportMailPayload);
        await db.SaveChangesAsync(cancellationToken);
        telemetry.Received(report.Reference, urls.Count);

        // Kept from here on, so the visitor leaving must not stop the rest, and nor may a failure.
        await WriteToSheetAsync(report);
        await mailbox.SendDueAsync();
        return report.Reference;
    }

    private async Task WriteToSheetAsync(FaultReport report)
    {
        try
        {
            await sheet.AppendAsync(report, CancellationToken.None);
            report.WrittenToSheet(time.GetUtcNow());
            await db.SaveChangesAsync(CancellationToken.None);
        }
        catch (Exception exception)
        {
            telemetry.SheetDeferred(report.Reference, exception);
        }
    }
}
