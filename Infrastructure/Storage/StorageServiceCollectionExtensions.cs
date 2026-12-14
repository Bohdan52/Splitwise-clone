using Amazon.Runtime;
using Amazon.S3;
using Microsoft.Extensions.Options;
using task2.Configuration;
using task2.Domain.Storage;

namespace task2.Infrastructure.Storage;

public static class StorageServiceCollectionExtensions
{
    public static IServiceCollection AddFileStorage(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddOptions<StorageOptions>()
            .Bind(configuration.GetSection(StorageOptions.SectionName));

        services.AddSingleton(sp => new Lazy<IAmazonS3>(
            () => CreateClient(sp.GetRequiredService<IOptions<StorageOptions>>().Value)));

        services.AddSingleton<IFileStorageService, S3FileStorageService>();
        return services;
    }

    private static IAmazonS3 CreateClient(StorageOptions o)
    {
        var config = new AmazonS3Config
        {
            ServiceURL = o.ServiceUrl,
            AuthenticationRegion = o.Region,
            ForcePathStyle = true,
            RequestChecksumCalculation = RequestChecksumCalculation.WHEN_REQUIRED,
            ResponseChecksumValidation = ResponseChecksumValidation.WHEN_REQUIRED
        };

        return new AmazonS3Client(new BasicAWSCredentials(o.AccessKeyId, o.SecretAccessKey), config);
    }
}