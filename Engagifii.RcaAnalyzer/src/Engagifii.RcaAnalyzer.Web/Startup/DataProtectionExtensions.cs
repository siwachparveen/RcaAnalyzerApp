using Azure.Identity;
using Azure.Storage.Blobs;
using Engagifii.RcaAnalyzer.Web.Configuration;
using Microsoft.AspNetCore.DataProtection;

namespace Engagifii.RcaAnalyzer.Web.Startup;

public static class DataProtectionExtensions
{
    public static IServiceCollection AddRcaDataProtection(
        this IServiceCollection services,
        IConfiguration configuration,
        IHostEnvironment environment)
    {
        var options = configuration.GetSection(Configuration.DataProtectionOptions.SectionName)
            .Get<Configuration.DataProtectionOptions>() ?? new Configuration.DataProtectionOptions();

        var builder = services.AddDataProtection()
            .SetApplicationName("Engagifii.RcaAnalyzer");

        if (!string.IsNullOrWhiteSpace(options.BlobUri))
        {
            var credential = new DefaultAzureCredential();
            builder.PersistKeysToAzureBlobStorage(new Uri(options.BlobUri), credential);
            if (!string.IsNullOrWhiteSpace(options.KeyVaultKeyId))
            {
                builder.ProtectKeysWithAzureKeyVault(new Uri(options.KeyVaultKeyId), credential);
            }
        }
        else
        {
            var keysPath = options.KeysPath;
            if (string.IsNullOrWhiteSpace(keysPath))
            {
                keysPath = Path.Combine(environment.ContentRootPath, "App_Data", "dp-keys");
            }

            Directory.CreateDirectory(keysPath);
            builder.PersistKeysToFileSystem(new DirectoryInfo(keysPath));
        }

        return services;
    }

    public static string DescribeDataProtection(IConfiguration configuration, IHostEnvironment environment)
    {
        var options = configuration.GetSection(Configuration.DataProtectionOptions.SectionName)
            .Get<Configuration.DataProtectionOptions>() ?? new Configuration.DataProtectionOptions();
        if (!string.IsNullOrWhiteSpace(options.BlobUri))
        {
            return string.IsNullOrWhiteSpace(options.KeyVaultKeyId)
                ? "Persistent (Azure Blob)"
                : "Persistent (Azure Blob + Key Vault)";
        }

        if (!string.IsNullOrWhiteSpace(options.KeysPath) || environment.IsDevelopment())
        {
            return "Persistent (file system)";
        }

        return "Not configured";
    }
}
