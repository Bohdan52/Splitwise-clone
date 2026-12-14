using Amazon.S3;
using Amazon.S3.Model;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Moq;
using task2.Configuration;
using task2.Domain.Storage;
using task2.Exceptions;
using task2.Infrastructure.Storage;

namespace task2.Tests;

public class S3FileStorageServiceTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 14, 12, 0, 0, TimeSpan.Zero);

    private sealed class FixedTimeProvider : TimeProvider
    {
        private readonly DateTimeOffset _now;
        public FixedTimeProvider(DateTimeOffset now) => _now = now;
        public override DateTimeOffset GetUtcNow() => _now;
    }

    private static StorageOptions ValidOptions() => new()
    {
        ServiceUrl = "https://s3.example.com",
        Region = "eu-central-1",
        BucketName = "receipts-bucket",
        AccessKeyId = "key",
        SecretAccessKey = "secret",
        PresignedUrlLifetimeMinutes = 15
    };

    private static S3FileStorageService CreateService(Mock<IAmazonS3> s3, StorageOptions? options = null) =>
        new(new Lazy<IAmazonS3>(() => s3.Object), Options.Create(options ?? ValidOptions()), new FixedTimeProvider(Now));

    [Fact]
    public async Task UploadAsync_ShouldSendPutObjectRequest()
    {
        var s3 = new Mock<IAmazonS3>();
        PutObjectRequest? captured = null;
        s3.Setup(x => x.PutObjectAsync(It.IsAny<PutObjectRequest>(), It.IsAny<CancellationToken>()))
          .Callback<PutObjectRequest, CancellationToken>((r, _) => captured = r)
          .ReturnsAsync(new PutObjectResponse());
        using var stream = new MemoryStream(new byte[] { 1, 2, 3 });

        await CreateService(s3).UploadAsync("receipts/e/f.jpg", stream, "image/jpeg");

        Assert.NotNull(captured);
        Assert.Equal("receipts-bucket", captured!.BucketName);
        Assert.Equal("receipts/e/f.jpg", captured.Key);
        Assert.Equal("image/jpeg", captured.ContentType);
        Assert.Same(stream, captured.InputStream);
        Assert.False(captured.AutoCloseStream);
    }

    [Fact]
    public void GetDownloadUrl_ShouldCreatePresignedGetUrl_ValidForConfiguredTime()
    {
        var s3 = new Mock<IAmazonS3>();
        GetPreSignedUrlRequest? captured = null;
        s3.Setup(x => x.GetPreSignedURL(It.IsAny<GetPreSignedUrlRequest>()))
          .Callback<GetPreSignedUrlRequest>(r => captured = r)
          .Returns("https://signed.example/receipt");

        var result = CreateService(s3).GetDownloadUrl("receipts/e/f.jpg");

        Assert.Equal("https://signed.example/receipt", result.Url);
        Assert.Equal(Now.AddMinutes(15), result.ExpiresAt);
        Assert.NotNull(captured);
        Assert.Equal("receipts-bucket", captured!.BucketName);
        Assert.Equal("receipts/e/f.jpg", captured.Key);
        Assert.Equal(HttpVerb.GET, captured.Verb);
        Assert.Equal(Now.AddMinutes(15).UtcDateTime, captured.Expires);
    }

    [Fact]
    public async Task DeleteAsync_ShouldDeleteObjectFromBucket()
    {
        var s3 = new Mock<IAmazonS3>();
        s3.Setup(x => x.DeleteObjectAsync("receipts-bucket", "receipts/e/f.jpg", It.IsAny<CancellationToken>()))
          .ReturnsAsync(new DeleteObjectResponse());

        await CreateService(s3).DeleteAsync("receipts/e/f.jpg");

        s3.Verify(x => x.DeleteObjectAsync("receipts-bucket", "receipts/e/f.jpg", It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task S3Errors_ShouldBecome503()
    {
        var s3 = new Mock<IAmazonS3>();
        s3.Setup(x => x.PutObjectAsync(It.IsAny<PutObjectRequest>(), It.IsAny<CancellationToken>()))
          .ThrowsAsync(new AmazonS3Exception("boom"));
        s3.Setup(x => x.DeleteObjectAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<CancellationToken>()))
          .ThrowsAsync(new AmazonS3Exception("boom"));
        s3.Setup(x => x.GetPreSignedURL(It.IsAny<GetPreSignedUrlRequest>()))
          .Throws(new AmazonS3Exception("boom"));
        var service = CreateService(s3);

        var upload = await Assert.ThrowsAsync<ExternalServiceUnavailableException>(
            () => service.UploadAsync("k", new MemoryStream(), "image/jpeg"));
        var delete = await Assert.ThrowsAsync<ExternalServiceUnavailableException>(
            () => service.DeleteAsync("k"));
        var url = Assert.Throws<ExternalServiceUnavailableException>(
            () => service.GetDownloadUrl("k"));

        Assert.Equal(503, upload.StatusCode);
        Assert.Equal(503, delete.StatusCode);
        Assert.Equal(503, url.StatusCode);
    }

    [Fact]
    public async Task MissingConfiguration_ShouldBecome503_WithoutCreatingClient()
    {
        var created = false;
        var service = new S3FileStorageService(
            new Lazy<IAmazonS3>(() => { created = true; return new Mock<IAmazonS3>().Object; }),
            Options.Create(new StorageOptions()),
            new FixedTimeProvider(Now));

        await Assert.ThrowsAsync<ExternalServiceUnavailableException>(
            () => service.UploadAsync("k", new MemoryStream(), "image/jpeg"));
        await Assert.ThrowsAsync<ExternalServiceUnavailableException>(() => service.DeleteAsync("k"));
        Assert.Throws<ExternalServiceUnavailableException>(() => service.GetDownloadUrl("k"));

        Assert.False(created);
    }

    [Fact]
    public void Container_ShouldResolveStorage_WithoutS3Settings()
    {
        var services = new ServiceCollection();
        services.AddSingleton(TimeProvider.System);
        services.AddFileStorage(new ConfigurationBuilder().Build());

        using var provider = services.BuildServiceProvider();

        Assert.NotNull(provider.GetRequiredService<IFileStorageService>());
    }
}