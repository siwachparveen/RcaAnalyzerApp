using Azure.Identity;
using Azure.Storage.Blobs;
using Engagifii.RcaAnalyzer.Application.Screenshot;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Engagifii.RcaAnalyzer.Web.Screenshot;

public interface IScreenshotBlobStore
{
    Task<string> SaveAsync(
        Guid userId,
        Guid screenshotId,
        Stream content,
        string contentType,
        string extension,
        CancellationToken cancellationToken = default);

    Task<(Stream Stream, string ContentType)?> OpenReadAsync(
        string storageKey,
        string contentType,
        CancellationToken cancellationToken = default);
}

public sealed class LocalScreenshotBlobStore : IScreenshotBlobStore
{
    private readonly string _root;

    public LocalScreenshotBlobStore(IOptions<ScreenshotAnalysisOptions> options, IHostEnvironment env)
    {
        var configured = options.Value.LocalStoragePath;
        _root = string.IsNullOrWhiteSpace(configured)
            ? Path.Combine(env.ContentRootPath, "App_Data", "screenshots")
            : configured;
        Directory.CreateDirectory(_root);
    }

    public async Task<string> SaveAsync(
        Guid userId,
        Guid screenshotId,
        Stream content,
        string contentType,
        string extension,
        CancellationToken cancellationToken = default)
    {
        var fileId = Guid.NewGuid().ToString("N");
        var relative = Path.Combine(
            "screenshots",
            userId.ToString("N"),
            screenshotId.ToString("N"),
            $"{fileId}{extension}");
        var full = Path.Combine(_root, relative);
        Directory.CreateDirectory(Path.GetDirectoryName(full)!);
        await using var fs = File.Create(full);
        await content.CopyToAsync(fs, cancellationToken);
        return relative.Replace('\\', '/');
    }

    public Task<(Stream Stream, string ContentType)?> OpenReadAsync(
        string storageKey,
        string contentType,
        CancellationToken cancellationToken = default)
    {
        // Prevent path traversal.
        var safe = storageKey.Replace('\\', '/').TrimStart('/');
        if (safe.Contains("..", StringComparison.Ordinal) || Path.IsPathRooted(safe))
        {
            return Task.FromResult<(Stream, string)?>(null);
        }

        var full = Path.GetFullPath(Path.Combine(_root, safe.Replace('/', Path.DirectorySeparatorChar)));
        var rootFull = Path.GetFullPath(_root);
        if (!full.StartsWith(rootFull, StringComparison.OrdinalIgnoreCase) || !File.Exists(full))
        {
            return Task.FromResult<(Stream, string)?>(null);
        }

        Stream stream = File.OpenRead(full);
        return Task.FromResult<(Stream, string)?>((stream, contentType));
    }
}

public sealed class AzureBlobScreenshotStore : IScreenshotBlobStore
{
    private readonly BlobContainerClient _container;
    private readonly ILogger<AzureBlobScreenshotStore> _logger;

    public AzureBlobScreenshotStore(IOptions<ScreenshotAnalysisOptions> options, ILogger<AzureBlobScreenshotStore> logger)
    {
        _logger = logger;
        var uri = options.Value.BlobContainerUri
            ?? throw new InvalidOperationException("ScreenshotAnalysis:BlobContainerUri is required for AzureBlob storage.");
        _container = new BlobContainerClient(new Uri(uri), new DefaultAzureCredential());
    }

    public async Task<string> SaveAsync(
        Guid userId,
        Guid screenshotId,
        Stream content,
        string contentType,
        string extension,
        CancellationToken cancellationToken = default)
    {
        var fileId = Guid.NewGuid().ToString("N");
        var key = $"screenshots/{userId:N}/{screenshotId:N}/{fileId}{extension}";
        var blob = _container.GetBlobClient(key);
        await blob.UploadAsync(content, overwrite: false, cancellationToken);
        await blob.SetHttpHeadersAsync(new global::Azure.Storage.Blobs.Models.BlobHttpHeaders { ContentType = contentType }, cancellationToken: cancellationToken);
        _logger.LogInformation("Stored screenshot blob key={Key} bytes unknown contentType={ContentType}", key, contentType);
        return key;
    }

    public async Task<(Stream Stream, string ContentType)?> OpenReadAsync(
        string storageKey,
        string contentType,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(storageKey) || storageKey.Contains("..", StringComparison.Ordinal))
        {
            return null;
        }

        var blob = _container.GetBlobClient(storageKey);
        if (!await blob.ExistsAsync(cancellationToken))
        {
            return null;
        }

        var download = await blob.DownloadStreamingAsync(cancellationToken: cancellationToken);
        return (download.Value.Content, contentType);
    }
}

public static class ScreenshotFileValidator
{
    private static readonly HashSet<string> AllowedExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".png", ".jpg", ".jpeg", ".webp"
    };

    private static readonly Dictionary<string, byte[][]> Signatures = new(StringComparer.OrdinalIgnoreCase)
    {
        [".png"] = [[0x89, 0x50, 0x4E, 0x47]],
        [".jpg"] = [[0xFF, 0xD8, 0xFF]],
        [".jpeg"] = [[0xFF, 0xD8, 0xFF]],
        [".webp"] = [[0x52, 0x49, 0x46, 0x46]] // RIFF....WEBP checked separately
    };

    public static (bool Ok, string? Error, string Extension, string ContentType) Validate(
        string? fileName,
        string? declaredContentType,
        ReadOnlySpan<byte> header,
        long sizeBytes,
        int maxBytes)
    {
        if (sizeBytes <= 0)
        {
            return (false, "Empty file.", "", "");
        }

        if (sizeBytes > maxBytes)
        {
            return (false, $"File exceeds maximum size of {maxBytes / (1024 * 1024)} MB.", "", "");
        }

        var ext = Path.GetExtension(fileName ?? "");
        if (string.IsNullOrWhiteSpace(ext) || !AllowedExtensions.Contains(ext))
        {
            return (false, "Unsupported file type. Use PNG, JPG, or WebP.", "", "");
        }

        if (!LooksLikeImage(ext, header))
        {
            return (false, "File content does not match an allowed image type.", "", "");
        }

        var contentType = NormalizeContentType(declaredContentType, ext);
        if (!IsAllowedContentType(contentType))
        {
            return (false, "Unsupported content type.", "", "");
        }

        // Sanitize original name — storage never uses it as key.
        var safeName = Path.GetFileName(fileName ?? $"screenshot{ext}");
        if (safeName.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
        {
            safeName = $"screenshot{ext}";
        }

        _ = safeName;
        return (true, null, ext.ToLowerInvariant(), contentType);
    }

    private static bool LooksLikeImage(string ext, ReadOnlySpan<byte> header)
    {
        if (header.Length < 4)
        {
            return false;
        }

        if (ext.Equals(".webp", StringComparison.OrdinalIgnoreCase))
        {
            if (header.Length < 12)
            {
                return false;
            }

            return header[0] == 0x52 && header[1] == 0x49 && header[2] == 0x46 && header[3] == 0x46
                   && header[8] == 0x57 && header[9] == 0x45 && header[10] == 0x42 && header[11] == 0x50;
        }

        if (!Signatures.TryGetValue(ext, out var sigs))
        {
            return false;
        }

        foreach (var sig in sigs)
        {
            if (header.Length < sig.Length)
            {
                continue;
            }

            var match = true;
            for (var i = 0; i < sig.Length; i++)
            {
                if (header[i] != sig[i])
                {
                    match = false;
                    break;
                }
            }

            if (match)
            {
                return true;
            }
        }

        return false;
    }

    private static string NormalizeContentType(string? declared, string ext) =>
        string.IsNullOrWhiteSpace(declared)
            ? ext.ToLowerInvariant() switch
            {
                ".png" => "image/png",
                ".webp" => "image/webp",
                _ => "image/jpeg"
            }
            : declared.Split(';')[0].Trim().ToLowerInvariant();

    private static bool IsAllowedContentType(string contentType) =>
        contentType is "image/png" or "image/jpeg" or "image/jpg" or "image/webp";
}
