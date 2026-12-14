using Amazon.Runtime;
using Amazon.S3;
using Amazon.S3.Model;
using Microsoft.Extensions.Options;
using task2.Configuration;
using task2.Domain.Storage;
using task2.Exceptions;

namespace task2.Infrastructure.Storage;

public class S3FileStorageService : IFileStorageService
{
    private readonly Lazy<IAmazonS3> _s3;
    private readonly StorageOptions _options;
    private readonly TimeProvider _time;

    public S3FileStorageService(Lazy<IAmazonS3> s3, IOptions<StorageOptions> options, TimeProvider time)
    {
        _s3 = s3;
        _options = options.Value;
        _time = time;
    }

    public async Task UploadAsync(string key, Stream content, string contentType, CancellationToken ct = default)
    {
        EnsureConfigured();

        var request = new PutObjectRequest
        {
            BucketName = _options.BucketName,
            Key = key,
            InputStream = content,
            ContentType = contentType,
            AutoCloseStream = false
        };

        try
        {
            await _s3.Value.PutObjectAsync(request, ct);
        }
        catch (Exception ex) when (IsStorageFailure(ex, ct))
        {
            throw Unavailable();
        }
    }

    public async Task DeleteAsync(string key, CancellationToken ct = default)
    {
        EnsureConfigured();

        try
        {
            await _s3.Value.DeleteObjectAsync(_options.BucketName, key, ct);
        }
        catch (Exception ex) when (IsStorageFailure(ex, ct))
        {
            throw Unavailable();
        }
    }

    public PresignedUrl GetDownloadUrl(string key)
    {
        EnsureConfigured();

        var expiresAt = _time.GetUtcNow().AddMinutes(_options.PresignedUrlLifetimeMinutes);
        var request = new GetPreSignedUrlRequest
        {
            BucketName = _options.BucketName,
            Key = key,
            Verb = HttpVerb.GET,
            Expires = expiresAt.UtcDateTime
        };

        try
        {
            return new PresignedUrl(_s3.Value.GetPreSignedURL(request), expiresAt);
        }
        catch (Exception ex) when (IsStorageFailure(ex, CancellationToken.None))
        {
            throw Unavailable();
        }
    }

    private void EnsureConfigured()
    {
        if (string.IsNullOrWhiteSpace(_options.ServiceUrl)
            || string.IsNullOrWhiteSpace(_options.Region)
            || string.IsNullOrWhiteSpace(_options.BucketName)
            || string.IsNullOrWhiteSpace(_options.AccessKeyId)
            || string.IsNullOrWhiteSpace(_options.SecretAccessKey))
        {
            throw new ExternalServiceUnavailableException("Сховище файлів не налаштоване.");
        }
    }

    private static bool IsStorageFailure(Exception ex, CancellationToken ct) =>
        ex is AmazonServiceException or AmazonClientException or HttpRequestException
        || (ex is OperationCanceledException && !ct.IsCancellationRequested);

    private static ExternalServiceUnavailableException Unavailable() =>
        new("Сховище файлів тимчасово недоступне.");
}