using System.Text.Json;
using Engagifii.RcaAnalyzer.Application.Abstractions;
using Engagifii.RcaAnalyzer.Application.Configuration;
using Engagifii.RcaAnalyzer.Application.Screenshot;
using Engagifii.RcaAnalyzer.Azure;
using Engagifii.RcaAnalyzer.Domain;
using Engagifii.RcaAnalyzer.Domain.Screenshot;
using Engagifii.RcaAnalyzer.Persistence;
using Engagifii.RcaAnalyzer.Persistence.Entities;
using Engagifii.RcaAnalyzer.Persistence.Services;
using Engagifii.RcaAnalyzer.Web.Services;
using Microsoft.Extensions.Options;

namespace Engagifii.RcaAnalyzer.Web.Screenshot;

public sealed class ScreenshotResourceMatcher
{
    private readonly IAzureResourceBrowser _browser;
    private readonly IOptions<RcaAnalyzerOptions> _options;
    private readonly IEnvironmentAccessService _environments;

    public ScreenshotResourceMatcher(
        IAzureResourceBrowser browser,
        IOptions<RcaAnalyzerOptions> options,
        IEnvironmentAccessService environments)
    {
        _browser = browser;
        _options = options;
        _environments = environments;
    }

    public async Task<IReadOnlyList<ScreenshotResourceMatch>> MatchAuthorizedAsync(
        AppUser user,
        string? detectedResourceName,
        string? environment,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(detectedResourceName))
        {
            return [];
        }

        if (string.IsNullOrWhiteSpace(environment))
        {
            return [];
        }

        await _environments.EnsureCanAccessEnvironmentAsync(user, environment, cancellationToken);

        var catalog = await _browser.ListAsync(cancellationToken: cancellationToken);
        var needle = detectedResourceName.Trim();
        var all = catalog.Plans.Concat(catalog.WebApps).Concat(catalog.AppInsights);
        var matches = new List<ScreenshotResourceMatch>();

        foreach (var item in all)
        {
            var exact = item.Name.Equals(needle, StringComparison.OrdinalIgnoreCase) ||
                        (item.ResourceId?.EndsWith("/" + needle, StringComparison.OrdinalIgnoreCase) ?? false);
            var fuzzy = item.Name.Contains(needle, StringComparison.OrdinalIgnoreCase) ||
                        needle.Contains(item.Name, StringComparison.OrdinalIgnoreCase);

            if (!exact && !fuzzy)
            {
                continue;
            }

            try
            {
                await _environments.EnsureCanAccessSubscriptionAsync(user, environment, item.SubscriptionId, cancellationToken);
            }
            catch (UnauthorizedAccessException)
            {
                continue;
            }

            var ai = ResolveAppInsights(item);
            matches.Add(new ScreenshotResourceMatch
            {
                Name = item.Name,
                Kind = item.Kind,
                SubscriptionId = item.SubscriptionId,
                ResourceGroup = item.ResourceGroup,
                ResourceId = item.ResourceId,
                Label = item.Label,
                Environment = environment,
                ExactNameMatch = exact,
                SuggestedAppInsightsName = ai?.ResourceName,
                SuggestedAppInsightsResourceId = ai?.ResourceId
            });
        }

        return matches
            .OrderByDescending(m => m.ExactNameMatch)
            .ThenBy(m => m.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    private KnownAppInsightsMapping? ResolveAppInsights(ResourcePickItem item)
    {
        var known = _options.Value.KnownAppInsights;
        return item.Kind switch
        {
            TargetKind.AppInsights => known.FirstOrDefault(k =>
                string.Equals(k.ResourceName, item.Name, StringComparison.OrdinalIgnoreCase)),
            TargetKind.WebApp => known.FirstOrDefault(k =>
                k.WebAppName?.Equals(item.Name, StringComparison.OrdinalIgnoreCase) == true),
            TargetKind.AppServicePlan => known.FirstOrDefault(k =>
                k.PlanName?.Equals(item.Name, StringComparison.OrdinalIgnoreCase) == true),
            _ => null
        };
    }
}

public sealed class ScreenshotTelemetryValidator
{
    private readonly IResourceResolver _resolver;
    private readonly IMetricsClient _metrics;
    private readonly ScreenshotAnalysisOptions _options;

    public ScreenshotTelemetryValidator(
        IResourceResolver resolver,
        IMetricsClient metrics,
        IOptions<ScreenshotAnalysisOptions> options)
    {
        _resolver = resolver;
        _metrics = metrics;
        _options = options.Value;
    }

    public async Task<ScreenshotValidationResult> ValidateAsync(
        ScreenshotAnalysisContext context,
        ScreenshotResourceMatch match,
        DateTimeOffset startUtc,
        DateTimeOffset endUtc,
        CancellationToken cancellationToken = default)
    {
        var result = new ScreenshotValidationResult
        {
            Resource =
            {
                Status = ScreenshotValidationStatus.Validated,
                Detail = $"Matched authorized resource {match.Name}"
            }
        };

        if (context.Timezone.Status == FieldDetectionStatus.Detected &&
            (context.Timezone.Value?.Equals("UTC", StringComparison.OrdinalIgnoreCase) == true ||
             context.Timezone.Value?.Equals("IST", StringComparison.OrdinalIgnoreCase) == true))
        {
            result.Timezone = new FieldValidationResult
            {
                Status = ScreenshotValidationStatus.Validated,
                Detail = context.Timezone.Value
            };
        }
        else if (context.Timezone.Status == FieldDetectionStatus.NotDetected)
        {
            result.Timezone = new FieldValidationResult
            {
                Status = ScreenshotValidationStatus.NotValidated,
                Detail = "Timezone not detected"
            };
        }
        else
        {
            result.Timezone = new FieldValidationResult
            {
                Status = ScreenshotValidationStatus.PartiallyValidated,
                Detail = "Timezone needs confirmation"
            };
        }

        if (context.PeakTimestampUtcStatus == FieldDetectionStatus.Detected && context.PeakTimestampUtc is not null)
        {
            result.Timestamp = new FieldValidationResult
            {
                Status = ScreenshotValidationStatus.Validated,
                Detail = context.PeakTimestampUtc.Value.ToString("u")
            };
        }
        else
        {
            result.Timestamp = new FieldValidationResult
            {
                Status = ScreenshotValidationStatus.NotValidated,
                Detail = "Peak timestamp not confirmed"
            };
        }

        result.ScreenshotPeakValue = context.PeakValue.Value ?? context.MetricValue.Value;
        var screenshotPeak = ScreenshotExtractionParser.TryParsePeakNumber(result.ScreenshotPeakValue);

        try
        {
            var request = new AnalysisRequest
            {
                SubscriptionId = match.SubscriptionId,
                ResourceGroup = match.ResourceGroup,
                TargetKind = match.Kind,
                TargetResourceIdOrName = match.ResourceId ?? match.Name,
                StartUtc = startUtc,
                EndUtc = endUtc,
                DisplayTimeZone = DisplayTimeZone.Utc,
                PreferredAppInsightsName = match.SuggestedAppInsightsName,
                PreferredAppInsightsResourceId = match.SuggestedAppInsightsResourceId
            };

            var target = await _resolver.ResolveAsync(request, cancellationToken);
            var series = await _metrics.GetMetricsAsync(target, startUtc, endUtc, cancellationToken);
            var metricHint = context.MetricName.Value ?? "";
            var preferred = series.FirstOrDefault(s =>
                metricHint.Contains("cpu", StringComparison.OrdinalIgnoreCase) &&
                s.Name.Contains("Cpu", StringComparison.OrdinalIgnoreCase))
                ?? series.FirstOrDefault(s =>
                    metricHint.Contains("memory", StringComparison.OrdinalIgnoreCase) &&
                    s.Name.Contains("Memory", StringComparison.OrdinalIgnoreCase))
                ?? series.FirstOrDefault();

            if (preferred is null || preferred.Points.Count == 0)
            {
                result.Metric = new FieldValidationResult
                {
                    Status = ScreenshotValidationStatus.NotValidated,
                    Detail = "No Azure metric points in the analysis window"
                };
            }
            else
            {
                var peak = preferred.PeakByMaximum() ?? preferred.PeakByAverage();
                var azureValue = peak?.Maximum ?? peak?.Average;
                result.AzurePeakValue = azureValue?.ToString("0.##");

                if (screenshotPeak is null || azureValue is null)
                {
                    result.Metric = new FieldValidationResult
                    {
                        Status = ScreenshotValidationStatus.PartiallyValidated,
                        Detail = "Azure metrics retrieved but peak comparison incomplete"
                    };
                }
                else
                {
                    var delta = Math.Abs(screenshotPeak.Value - azureValue.Value);
                    result.DifferenceSummary = $"{delta:0.##}";
                    var tolerance = _options.MetricMatchTolerancePercent;
                    // Absolute percent points for CPU/memory style metrics.
                    if (delta <= tolerance)
                    {
                        result.Metric = new FieldValidationResult
                        {
                            Status = ScreenshotValidationStatus.Validated,
                            Detail = $"Difference {delta:0.##} within tolerance {tolerance}"
                        };
                    }
                    else
                    {
                        result.Metric = new FieldValidationResult
                        {
                            Status = ScreenshotValidationStatus.Mismatch,
                            Detail = $"Screenshot {screenshotPeak} vs Azure {azureValue:0.##}"
                        };
                    }
                }
            }
        }
        catch (Exception)
        {
            result.Metric = new FieldValidationResult
            {
                Status = ScreenshotValidationStatus.NotValidated,
                Detail = "Azure telemetry could not be queried for validation"
            };
            result.Message = "Screenshot analyzed, but Azure validation failed.";
        }

        result.OverallStatus = Aggregate(result);
        result.Message ??= result.OverallStatus switch
        {
            ScreenshotValidationStatus.Validated => "Telemetry validated",
            ScreenshotValidationStatus.Mismatch => "Telemetry mismatch — review context before RCA",
            ScreenshotValidationStatus.PartiallyValidated => "Partially validated — review before RCA",
            _ => "Not validated"
        };
        return result;
    }

    private static ScreenshotValidationStatus Aggregate(ScreenshotValidationResult result)
    {
        var statuses = new[]
        {
            result.Resource.Status,
            result.Metric.Status,
            result.Timestamp.Status,
            result.Timezone.Status
        };

        if (statuses.Any(s => s == ScreenshotValidationStatus.Mismatch))
        {
            return ScreenshotValidationStatus.Mismatch;
        }

        if (statuses.All(s => s == ScreenshotValidationStatus.Validated))
        {
            return ScreenshotValidationStatus.Validated;
        }

        if (statuses.Any(s => s == ScreenshotValidationStatus.Validated || s == ScreenshotValidationStatus.PartiallyValidated))
        {
            return ScreenshotValidationStatus.PartiallyValidated;
        }

        return ScreenshotValidationStatus.NotValidated;
    }
}

public sealed class ScreenshotAnalysisWorkflowService
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = false
    };

    private readonly ScreenshotAnalysisOptions _options;
    private readonly IScreenshotContextExtractor _extractor;
    private readonly IScreenshotBlobStore _store;
    private readonly IScreenshotAnalysisStore _db;
    private readonly IAuditService _audit;
    private readonly ScreenshotResourceMatcher _matcher;
    private readonly ScreenshotTelemetryValidator _validator;
    private readonly AnalysisAuthorizationService _analysisAuth;
    private readonly IEnvironmentAccessService _environments;

    public ScreenshotAnalysisWorkflowService(
        IOptions<ScreenshotAnalysisOptions> options,
        IScreenshotContextExtractor extractor,
        IScreenshotBlobStore store,
        IScreenshotAnalysisStore db,
        IAuditService audit,
        ScreenshotResourceMatcher matcher,
        ScreenshotTelemetryValidator validator,
        AnalysisAuthorizationService analysisAuth,
        IEnvironmentAccessService environments)
    {
        _options = options.Value;
        _extractor = extractor;
        _store = store;
        _db = db;
        _audit = audit;
        _matcher = matcher;
        _validator = validator;
        _analysisAuth = analysisAuth;
        _environments = environments;
    }

    public bool IsProviderConfigured => _extractor.IsConfigured;

    public async Task<ScreenshotUploadResult> UploadAndExtractAsync(
        AppUser user,
        Stream content,
        string? fileName,
        string? contentType,
        string? correlationId,
        CancellationToken cancellationToken = default)
    {
        await using var buffer = new MemoryStream();
        await content.CopyToAsync(buffer, cancellationToken);
        var bytes = buffer.ToArray();
        var headerLen = Math.Min(16, bytes.Length);
        var headerBytes = new byte[headerLen];
        Array.Copy(bytes, headerBytes, headerLen);

        var (ok, error, extension, normalizedType) = ScreenshotFileValidator.Validate(
            fileName, contentType, headerBytes, bytes.Length, _options.MaxFileSizeBytes);
        if (!ok)
        {
            throw new InvalidOperationException(error ?? "Invalid screenshot file.");
        }

        if (!_extractor.IsConfigured)
        {
            throw new InvalidOperationException(
                "Screenshot analysis is not configured. Please configure an image analysis provider or use Manual Analysis.");
        }

        var id = Guid.NewGuid();
        var corr = string.IsNullOrWhiteSpace(correlationId) ? CorrelationIds.NewRca() : correlationId;
        buffer.Position = 0;
        var storageKey = await _store.SaveAsync(user.Id, id, buffer, normalizedType, extension, cancellationToken);

        buffer.Position = 0;
        var extracted = await _extractor.ExtractAsync(buffer, normalizedType, cancellationToken);
        var extractionStatus = extracted.Warnings.Any(w => w.Contains("not configured", StringComparison.OrdinalIgnoreCase))
            ? ScreenshotExtractionStatus.NotConfigured.ToString()
            : ScreenshotExtractionStatus.Extracted.ToString();

        var entity = new ScreenshotAnalysis
        {
            Id = id,
            UploadedByUserId = user.Id,
            StorageKey = storageKey,
            OriginalFileName = Path.GetFileName(fileName ?? $"screenshot{extension}"),
            ContentType = normalizedType,
            FileSizeBytes = bytes.Length,
            ExtractionStatus = extractionStatus,
            ValidationStatus = ScreenshotValidationStatus.NotValidated.ToString(),
            ExtractedContextJson = JsonSerializer.Serialize(extracted, JsonOptions),
            EditedContextJson = JsonSerializer.Serialize(extracted, JsonOptions),
            CorrelationId = corr,
            ProviderName = _extractor.ProviderName,
            Environment = extracted.InferredEnvironmentHint
        };

        await _db.CreateAsync(entity, cancellationToken);

        await _audit.WriteAsync(new AuditWriteRequest
        {
            UserId = user.Id,
            UserDisplayName = user.DisplayName,
            Action = AuditActions.ScreenshotUploaded,
            ResourceType = "Screenshot",
            ResourceId = id.ToString(),
            Success = true,
            CorrelationId = corr,
            Result = normalizedType,
            Details = $"size={bytes.Length}"
        }, cancellationToken);

        await _audit.WriteAsync(new AuditWriteRequest
        {
            UserId = user.Id,
            UserDisplayName = user.DisplayName,
            Action = AuditActions.ScreenshotContextExtracted,
            ResourceType = "Screenshot",
            ResourceId = id.ToString(),
            Resource = extracted.ResourceName.Value,
            Environment = entity.Environment,
            Success = true,
            CorrelationId = corr,
            Result = extractionStatus,
            Details = $"provider={_extractor.ProviderName}"
        }, cancellationToken);

        return new ScreenshotUploadResult(entity.Id, corr, extracted, entity.Environment);
    }

    public async Task<ScreenshotAnalysis?> GetOwnedAsync(Guid id, Guid userId, bool isAdmin, CancellationToken cancellationToken = default)
    {
        var entity = await _db.GetAsync(id, cancellationToken);
        if (entity is null)
        {
            return null;
        }

        if (!isAdmin && entity.UploadedByUserId != userId)
        {
            return null;
        }

        return entity;
    }

    public async Task<(Stream Stream, string ContentType)?> OpenSourceAsync(
        Guid id,
        Guid userId,
        bool isAdmin,
        CancellationToken cancellationToken = default)
    {
        var entity = await GetOwnedAsync(id, userId, isAdmin, cancellationToken);
        if (entity is null)
        {
            return null;
        }

        return await _store.OpenReadAsync(entity.StorageKey, entity.ContentType, cancellationToken);
    }

    public async Task<IReadOnlyList<ScreenshotResourceMatch>> MatchAsync(
        AppUser user,
        Guid screenshotId,
        string environment,
        ScreenshotAnalysisContext context,
        CancellationToken cancellationToken = default)
    {
        await _environments.EnsureCanAccessEnvironmentAsync(user, environment, cancellationToken);
        var matches = await _matcher.MatchAuthorizedAsync(user, context.ResourceName.Value, environment, cancellationToken);

        var entity = await _db.GetAsync(screenshotId, cancellationToken)
            ?? throw new InvalidOperationException("Screenshot analysis not found.");
        if (entity.UploadedByUserId != user.Id && user.Role != AppRoles.Administrator)
        {
            throw new UnauthorizedAccessException("Not authorized to access this screenshot.");
        }

        entity.Environment = environment;
        entity.EditedContextJson = JsonSerializer.Serialize(context, JsonOptions);
        entity.MatchedResourceJson = JsonSerializer.Serialize(matches, JsonOptions);
        await _db.UpdateAsync(entity, cancellationToken);
        return matches;
    }

    public async Task<ScreenshotValidationResult> ValidateAsync(
        AppUser user,
        Guid screenshotId,
        string environment,
        ScreenshotAnalysisContext context,
        ScreenshotResourceMatch match,
        DateTimeOffset startUtc,
        DateTimeOffset endUtc,
        CancellationToken cancellationToken = default)
    {
        await _analysisAuth.EnsureCanAnalyzeAsync(
            user,
            environment,
            new AnalysisRequest
            {
                SubscriptionId = match.SubscriptionId,
                ResourceGroup = match.ResourceGroup,
                TargetKind = match.Kind,
                TargetResourceIdOrName = match.ResourceId ?? match.Name,
                StartUtc = startUtc,
                EndUtc = endUtc,
                DisplayTimeZone = DisplayTimeZone.Utc
            },
            cancellationToken: cancellationToken);

        var validation = await _validator.ValidateAsync(context, match, startUtc, endUtc, cancellationToken);
        var entity = await _db.GetAsync(screenshotId, cancellationToken)
            ?? throw new InvalidOperationException("Screenshot analysis not found.");

        entity.ValidationStatus = validation.OverallStatus.ToString();
        entity.ValidationResultJson = JsonSerializer.Serialize(validation, JsonOptions);
        entity.EditedContextJson = JsonSerializer.Serialize(context, JsonOptions);
        entity.MatchedResourceJson = JsonSerializer.Serialize(match, JsonOptions);
        entity.Environment = environment;
        await _db.UpdateAsync(entity, cancellationToken);

        await _audit.WriteAsync(new AuditWriteRequest
        {
            UserId = user.Id,
            UserDisplayName = user.DisplayName,
            Action = validation.OverallStatus is ScreenshotValidationStatus.Validated or ScreenshotValidationStatus.PartiallyValidated
                ? AuditActions.ScreenshotValidated
                : AuditActions.ScreenshotValidationFailed,
            ResourceType = "Screenshot",
            ResourceId = screenshotId.ToString(),
            Resource = match.Name,
            Environment = environment,
            Success = validation.OverallStatus != ScreenshotValidationStatus.Mismatch,
            CorrelationId = entity.CorrelationId,
            Result = validation.OverallStatus.ToString(),
            Details = validation.Message
        }, cancellationToken);

        return validation;
    }

    public async Task OverrideValidationAsync(
        AppUser user,
        Guid screenshotId,
        string reason,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(reason) || reason.Trim().Length < 8)
        {
            throw new InvalidOperationException("Override reason is required.");
        }

        var entity = await _db.GetAsync(screenshotId, cancellationToken)
            ?? throw new InvalidOperationException("Screenshot analysis not found.");
        if (entity.UploadedByUserId != user.Id && user.Role != AppRoles.Administrator)
        {
            throw new UnauthorizedAccessException();
        }

        entity.ValidationStatus = ScreenshotValidationStatus.Overridden.ToString();
        entity.OverrideReason = reason.Trim();
        await _db.UpdateAsync(entity, cancellationToken);

        await _audit.WriteAsync(new AuditWriteRequest
        {
            UserId = user.Id,
            UserDisplayName = user.DisplayName,
            Action = AuditActions.ScreenshotValidationOverridden,
            ResourceType = "Screenshot",
            ResourceId = screenshotId.ToString(),
            Environment = entity.Environment,
            Success = true,
            CorrelationId = entity.CorrelationId,
            Details = "Validation overridden with user-provided reason"
        }, cancellationToken);
    }

    public AnalysisRequest BuildAnalysisRequest(
        ScreenshotAnalysisContext context,
        ScreenshotResourceMatch match,
        DateTimeOffset startUtc,
        DateTimeOffset endUtc,
        DisplayTimeZone displayTz) =>
        new()
        {
            SubscriptionId = match.SubscriptionId,
            ResourceGroup = match.ResourceGroup,
            TargetKind = match.Kind,
            TargetResourceIdOrName = match.ResourceId ?? match.Name,
            StartUtc = startUtc,
            EndUtc = endUtc,
            DisplayTimeZone = displayTz,
            PreferredAppInsightsName = match.SuggestedAppInsightsName,
            PreferredAppInsightsResourceId = match.SuggestedAppInsightsResourceId
        };

    public async Task MarkAnalysisStartedAsync(AppUser user, Guid screenshotId, Guid analysisRunId, CancellationToken cancellationToken = default)
    {
        var entity = await _db.GetAsync(screenshotId, cancellationToken)
            ?? throw new InvalidOperationException("Screenshot analysis not found.");
        entity.AnalysisRunId = analysisRunId;
        await _db.UpdateAsync(entity, cancellationToken);

        await _audit.WriteAsync(new AuditWriteRequest
        {
            UserId = user.Id,
            UserDisplayName = user.DisplayName,
            Action = AuditActions.ScreenshotAnalysisStarted,
            ResourceType = "Screenshot",
            ResourceId = screenshotId.ToString(),
            Environment = entity.Environment,
            Success = true,
            CorrelationId = entity.CorrelationId,
            Result = analysisRunId.ToString()
        }, cancellationToken);
    }
}

public sealed record ScreenshotUploadResult(
    Guid ScreenshotId,
    string CorrelationId,
    ScreenshotAnalysisContext Context,
    string? EnvironmentHint);
