namespace task2.Domain.Storage;

public record PresignedUrl(string Url, DateTimeOffset ExpiresAt);

public interface IFileStorageService
{
    Task UploadAsync(string key, Stream content, string contentType, CancellationToken ct = default);
    Task DeleteAsync(string key, CancellationToken ct = default);
    PresignedUrl GetDownloadUrl(string key);
}