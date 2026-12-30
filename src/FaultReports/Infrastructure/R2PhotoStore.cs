using System.Net;
using Amazon.Runtime;
using Amazon.S3;
using Amazon.S3.Model;
using Fff.Platform.FaultReports.Core;
using Microsoft.Extensions.Options;

namespace Fff.Platform.FaultReports.Infrastructure;

/// <summary>Cloudflare R2, through its S3 interface. A lifecycle rule on the bucket deletes photos after 360 days.</summary>
public sealed class R2PhotoStore(IOptions<FaultReportServiceOptions> options) : IPhotoStore, IDisposable
{
    private readonly AmazonS3Client _s3 = new(
        new BasicAWSCredentials(options.Value.PhotoAccessKeyId, options.Value.PhotoSecretAccessKey),
        new AmazonS3Config
        {
            ServiceURL = options.Value.PhotoServiceUrl,
            AuthenticationRegion = "auto",
            ForcePathStyle = true,
            Timeout = TimeSpan.FromSeconds(30),
            // R2 does not take the checksums the SDK adds by default.
            RequestChecksumCalculation = RequestChecksumCalculation.WHEN_REQUIRED,
            ResponseChecksumValidation = ResponseChecksumValidation.WHEN_REQUIRED,
        });

    public Task PutAsync(string key, Stream content, string contentType, CancellationToken cancellationToken) => _s3.PutObjectAsync(new PutObjectRequest
    {
        BucketName = options.Value.PhotoBucket,
        Key = key,
        InputStream = content,
        ContentType = contentType,
        DisablePayloadSigning = true,
    }, cancellationToken);

    public async Task<StoredPhoto?> GetAsync(string key, CancellationToken cancellationToken)
    {
        try
        {
            var photo = await _s3.GetObjectAsync(options.Value.PhotoBucket, key, cancellationToken);
            return new(photo.ResponseStream, photo.Headers.ContentType);
        }
        catch (AmazonS3Exception exception) when (exception.StatusCode == HttpStatusCode.NotFound)
        {
            return null;
        }
    }

    public void Dispose() => _s3.Dispose();
}
