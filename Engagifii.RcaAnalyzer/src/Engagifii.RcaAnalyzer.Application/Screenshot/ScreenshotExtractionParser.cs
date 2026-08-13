using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using Engagifii.RcaAnalyzer.Domain;
using Engagifii.RcaAnalyzer.Domain.Screenshot;

namespace Engagifii.RcaAnalyzer.Application.Screenshot;

/// <summary>
/// Parses provider JSON into <see cref="ScreenshotAnalysisContext"/> without inventing missing fields.
/// </summary>
public static class ScreenshotExtractionParser
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true
    };

    public static ScreenshotAnalysisContext FromProviderJson(string? json, string providerName)
    {
        var ctx = new ScreenshotAnalysisContext { ProviderName = providerName };
        if (string.IsNullOrWhiteSpace(json))
        {
            ctx.Warnings.Add("Provider returned empty extraction payload.");
            return ctx;
        }

        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;

        ctx.ResourceName = ReadString(root, "resourceName", "resource");
        ctx.ResourceType = ReadString(root, "resourceType");
        ctx.MetricName = ReadString(root, "metricName", "metric");
        ctx.MetricValue = ReadString(root, "metricValue");
        ctx.PeakValue = ReadString(root, "peakValue", "peak");
        ctx.PeakTimestampRaw = ReadString(root, "peakTimestamp", "peakTime", "peakTimestampRaw");
        ctx.ChartRangeRaw = ReadString(root, "chartRange", "chartWindow");
        ctx.Timezone = ReadString(root, "timezone", "timeZone");
        ctx.Subscription = ReadString(root, "subscription", "subscriptionId");
        ctx.ResourceGroup = ReadString(root, "resourceGroup");
        ctx.ApplicationInsightsName = ReadString(root, "applicationInsightsName", "appInsightsName");
        ctx.ChartTitle = ReadString(root, "chartTitle");
        ctx.Aggregation = ReadString(root, "aggregation");
        ctx.TimeGranularity = ReadString(root, "timeGranularity", "granularity");
        ctx.MetricNamespace = ReadString(root, "metricNamespace");

        if (root.TryGetProperty("filters", out var filters) && filters.ValueKind == JsonValueKind.Array)
        {
            foreach (var f in filters.EnumerateArray())
            {
                if (f.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(f.GetString()))
                {
                    ctx.DetectedFilters.Add(f.GetString()!);
                }
            }
        }

        if (root.TryGetProperty("warnings", out var warnings) && warnings.ValueKind == JsonValueKind.Array)
        {
            foreach (var w in warnings.EnumerateArray())
            {
                if (w.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(w.GetString()))
                {
                    ctx.Warnings.Add(w.GetString()!);
                }
            }
        }

        if (root.TryGetProperty("environmentHint", out var env) && env.ValueKind == JsonValueKind.String)
        {
            ctx.InferredEnvironmentHint = NormalizeEnvironmentHint(env.GetString());
        }
        else if (ctx.ResourceName.Value is not null)
        {
            ctx.InferredEnvironmentHint = InferEnvironmentFromName(ctx.ResourceName.Value);
        }

        TryResolveTimestamps(ctx);
        return ctx;
    }

    public static void TryResolveTimestamps(ScreenshotAnalysisContext ctx)
    {
        var tzField = ctx.Timezone;
        DisplayTimeZone? displayTz = null;
        if (tzField.Status == FieldDetectionStatus.Detected && !string.IsNullOrWhiteSpace(tzField.Value))
        {
            try
            {
                displayTz = TimeZoneUtil.ParseDisplayTimeZone(tzField.Value);
            }
            catch (ArgumentException)
            {
                // Only UTC/IST supported for RCA windows — leave NeedsConfirmation.
                ctx.Timezone = ExtractedField<string>.NeedsConfirmation(tzField.Value, "Timezone detected but not UTC/IST.");
                ctx.Warnings.Add($"Timezone '{tzField.Value}' requires confirmation (RCA supports UTC or IST).");
            }
        }

        if (ctx.PeakTimestampRaw.Status == FieldDetectionStatus.Detected &&
            !string.IsNullOrWhiteSpace(ctx.PeakTimestampRaw.Value))
        {
            if (displayTz is null)
            {
                ctx.PeakTimestampUtc = null;
                ctx.PeakTimestampUtcStatus = FieldDetectionStatus.NeedsConfirmation;
                ctx.Warnings.Add("Peak timestamp cannot be converted to UTC without a confirmed timezone.");
            }
            else
            {
                try
                {
                    ctx.PeakTimestampUtc = TimeZoneUtil.ParseToUtc(NormalizeDateTimeRaw(ctx.PeakTimestampRaw.Value), displayTz.Value);
                    ctx.PeakTimestampUtcStatus = FieldDetectionStatus.Detected;
                }
                catch
                {
                    ctx.PeakTimestampUtc = null;
                    ctx.PeakTimestampUtcStatus = FieldDetectionStatus.NeedsConfirmation;
                    ctx.Warnings.Add($"Could not parse peak timestamp '{ctx.PeakTimestampRaw.Value}'.");
                }
            }
        }

        if (ctx.ChartRangeRaw.Status == FieldDetectionStatus.Detected &&
            !string.IsNullOrWhiteSpace(ctx.ChartRangeRaw.Value) &&
            displayTz is not null)
        {
            var parts = Regex.Split(ctx.ChartRangeRaw.Value, @"\s*(?:→|->|to|–|-)\s*", RegexOptions.IgnoreCase);
            if (parts.Length == 2)
            {
                try
                {
                    ctx.ChartStartUtc = TimeZoneUtil.ParseToUtc(NormalizeDateTimeRaw(parts[0]), displayTz.Value);
                    ctx.ChartEndUtc = TimeZoneUtil.ParseToUtc(NormalizeDateTimeRaw(parts[1]), displayTz.Value);
                }
                catch
                {
                    ctx.Warnings.Add("Chart range could not be parsed into UTC.");
                }
            }
        }
    }

    public static (DateTimeOffset StartUtc, DateTimeOffset EndUtc)? RecommendWindow(
        ScreenshotAnalysisContext ctx,
        int plusMinusMinutes)
    {
        if (ctx.PeakTimestampUtcStatus != FieldDetectionStatus.Detected || ctx.PeakTimestampUtc is null)
        {
            return null;
        }

        var peak = ctx.PeakTimestampUtc.Value;
        var delta = TimeSpan.FromMinutes(Math.Clamp(plusMinusMinutes, 1, 60));
        return (peak - delta, peak + delta);
    }

    public static double? TryParsePeakNumber(string? peak)
    {
        if (string.IsNullOrWhiteSpace(peak))
        {
            return null;
        }

        var m = Regex.Match(peak, @"[-+]?\d+(\.\d+)?");
        if (!m.Success)
        {
            return null;
        }

        return double.TryParse(m.Value, NumberStyles.Float, CultureInfo.InvariantCulture, out var v) ? v : null;
    }

    private static ExtractedField<string> ReadString(JsonElement root, params string[] names)
    {
        foreach (var name in names)
        {
            if (!root.TryGetProperty(name, out var prop))
            {
                continue;
            }

            if (prop.ValueKind == JsonValueKind.Null || prop.ValueKind == JsonValueKind.Undefined)
            {
                continue;
            }

            if (prop.ValueKind == JsonValueKind.String)
            {
                var s = prop.GetString();
                if (string.IsNullOrWhiteSpace(s) ||
                    s.Equals("null", StringComparison.OrdinalIgnoreCase) ||
                    s.Equals("unknown", StringComparison.OrdinalIgnoreCase) ||
                    s.Equals("not detected", StringComparison.OrdinalIgnoreCase))
                {
                    return ExtractedField<string>.NotDetected();
                }

                double? conf = null;
                var confName = name + "Confidence";
                if (root.TryGetProperty(confName, out var c) && c.TryGetDouble(out var cd))
                {
                    conf = cd;
                }

                return ExtractedField<string>.Detected(s.Trim(), confidence: conf);
            }
        }

        return ExtractedField<string>.NotDetected();
    }

    private static string NormalizeDateTimeRaw(string raw)
    {
        var s = raw.Trim();
        s = Regex.Replace(s, @"\s+IST\b", "", RegexOptions.IgnoreCase);
        s = Regex.Replace(s, @"\s+UTC\b", "", RegexOptions.IgnoreCase);
        return s.Trim();
    }

    private static string? NormalizeEnvironmentHint(string? hint)
    {
        if (string.IsNullOrWhiteSpace(hint))
        {
            return null;
        }

        var h = hint.Trim().ToLowerInvariant();
        if (h.Contains("preprod") || h.Contains("pre-prod") || h.Contains("pre production"))
        {
            return "Pre-Production";
        }

        if (h.Contains("prod"))
        {
            return "Production";
        }

        if (h.Contains("qa"))
        {
            return "QA";
        }

        if (h.Contains("dev"))
        {
            return "Development";
        }

        return null;
    }

    private static string? InferEnvironmentFromName(string resourceName)
    {
        var n = resourceName.ToLowerInvariant();
        if (n.Contains("preprod") || n.Contains("pre-prod") || n.Contains("staging"))
        {
            return "Pre-Production";
        }

        if (n.Contains("production") || n.Contains("-prod-") || n.EndsWith("-prod"))
        {
            return "Production";
        }

        if (n.Contains("-qa-") || n.EndsWith("-qa") || n.Contains("quality"))
        {
            return "QA";
        }

        if (n.Contains("dev") || n.Contains("development"))
        {
            return "Development";
        }

        return null;
    }
}
