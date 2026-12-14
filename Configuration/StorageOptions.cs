namespace task2.Configuration;

public class StorageOptions
{
    public const string SectionName = "Storage";

    public string ServiceUrl { get; set; } = "";
    public string Region { get; set; } = "";
    public string BucketName { get; set; } = "";
    public string AccessKeyId { get; set; } = "";
    public string SecretAccessKey { get; set; } = "";

    public long MaxFileSizeBytes { get; set; } = 5 * 1024 * 1024;
    public int PresignedUrlLifetimeMinutes { get; set; } = 15;
}