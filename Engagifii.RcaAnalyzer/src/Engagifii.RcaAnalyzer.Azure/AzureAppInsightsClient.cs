using System.Text.Json;
using Azure;
using Azure.Core;
using Azure.Monitor.Query;
using Azure.Monitor.Query.Models;
using Engagifii.RcaAnalyzer.Application.Abstractions;
using Engagifii.RcaAnalyzer.Domain;
using Microsoft.Extensions.Logging;

namespace Engagifii.RcaAnalyzer.Azure;

public sealed class AzureAppInsightsClient : IAppInsightsClient
{
    private readonly AzureCredentialProvider _credentials;
    private readonly ILogger<AzureAppInsightsClient>? _logger;

    public AzureAppInsightsClient(AzureCredentialProvider credentials, ILogger<AzureAppInsightsClient>? logger = null)
    {
        _credentials = credentials;
        _logger = logger;
    }

    public async Task<(IReadOnlyList<AiRequestRow> Requests, IReadOnlyList<AiDependencyRow> Dependencies, IReadOnlyList<AiExceptionRow> Exceptions, IReadOnlyList<EvidenceItem> Evidence)>
        QueryWindowAsync(ResolvedTarget target, AnalysisRequest request, CancellationToken cancellationToken = default)
    {
        var evidence = new List<EvidenceItem>();
        if (string.IsNullOrWhiteSpace(target.AppInsightsResourceId) && string.IsNullOrWhiteSpace(target.AppInsightsAppId))
        {
            evidence.Add(new EvidenceItem
            {
                Id = "ai-missing",
                Kind = "warning",
                Description = "No Application Insights resourceId/appId resolved — telemetry queries skipped."
            });
            return ([], [], [], evidence);
        }

        var filter = BuildFilter(request);
        var requestsKql = $"""
            requests
            | where timestamp >= datetime({request.StartUtc.UtcDateTime:o}) and timestamp < datetime({request.EndUtc.UtcDateTime:o})
            {filter}
            | extend TenantId = tostring(customDimensions["TenantId"]),
                     TenantCode = tostring(customDimensions["TenantCode"])
            | project timestamp, id, name, url, duration, resultCode, success, operation_Id, cloud_RoleInstance, TenantId, TenantCode
            | order by timestamp asc
            | take 5000
            """;

        var depsKql = $"""
            dependencies
            | where timestamp >= datetime({request.StartUtc.UtcDateTime:o}) and timestamp < datetime({request.EndUtc.UtcDateTime:o})
            | project timestamp, id, type, name, target, data, duration, success, operation_Id, resultCode
            | order by timestamp asc
            | take 8000
            """;

        var exKql = $"""
            exceptions
            | where timestamp >= datetime({request.StartUtc.UtcDateTime:o}) and timestamp < datetime({request.EndUtc.UtcDateTime:o})
            | project timestamp, type, outerMessage, operation_Id, problemId
            | order by timestamp asc
            | take 500
            """;

        evidence.Add(new EvidenceItem { Id = "kql-requests", Kind = "kql", Description = "requests window", QueryOrPath = requestsKql });
        evidence.Add(new EvidenceItem { Id = "kql-dependencies", Kind = "kql", Description = "dependencies window", QueryOrPath = depsKql });
        evidence.Add(new EvidenceItem { Id = "kql-exceptions", Kind = "kql", Description = "exceptions window", QueryOrPath = exKql });

        if (!string.IsNullOrWhiteSpace(target.AppInsightsResourceId))
        {
            try
            {
                var client = new LogsQueryClient(_credentials.Credential);
                var tr = new QueryTimeRange(request.StartUtc, request.EndUtc);
                var resourceId = new ResourceIdentifier(target.AppInsightsResourceId);

                var reqResp = await client.QueryResourceAsync(resourceId, requestsKql, tr, cancellationToken: cancellationToken)
                    .ConfigureAwait(false);
                var depResp = await client.QueryResourceAsync(resourceId, depsKql, tr, cancellationToken: cancellationToken)
                    .ConfigureAwait(false);
                var exResp = await client.QueryResourceAsync(resourceId, exKql, tr, cancellationToken: cancellationToken)
                    .ConfigureAwait(false);

                return (
                    ParseRequests(reqResp.Value.Table),
                    ParseDependencies(depResp.Value.Table),
                    ParseExceptions(exResp.Value.Table),
                    evidence);
            }
            catch (Exception ex)
            {
                _logger?.LogWarning(ex, "LogsQueryClient QueryResource failed; trying App Insights REST appId API if configured");
                evidence.Add(new EvidenceItem
                {
                    Id = "ai-resource-query-error",
                    Kind = "warning",
                    Description = $"Resource query failed: {ex.Message}"
                });
            }
        }

        if (!string.IsNullOrWhiteSpace(target.AppInsightsAppId))
        {
            var (reqs, deps, exs) = await QueryViaAppIdApiAsync(
                target.AppInsightsAppId, requestsKql, depsKql, exKql, cancellationToken).ConfigureAwait(false);
            evidence.Add(new EvidenceItem
            {
                Id = "ai-appid-api",
                Kind = "api",
                Description = "Queried via Application Insights appId REST API"
            });
            return (reqs, deps, exs, evidence);
        }

        return ([], [], [], evidence);
    }

    private async Task<(IReadOnlyList<AiRequestRow>, IReadOnlyList<AiDependencyRow>, IReadOnlyList<AiExceptionRow>)>
        QueryViaAppIdApiAsync(string appId, string requestsKql, string depsKql, string exKql, CancellationToken ct)
    {
        var token = await _credentials.Credential
            .GetTokenAsync(new TokenRequestContext(["https://api.applicationinsights.io/.default"]), ct)
            .ConfigureAwait(false);

        using var http = new HttpClient();
        http.DefaultRequestHeaders.Authorization =
            new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", token.Token);

        async Task<JsonDocument> Run(string kql)
        {
            var url = $"https://api.applicationinsights.io/v1/apps/{appId}/query";
            using var content = new StringContent(
                JsonSerializer.Serialize(new { query = kql }),
                System.Text.Encoding.UTF8,
                "application/json");
            using var resp = await http.PostAsync(url, content, ct).ConfigureAwait(false);
            var body = await resp.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
            if (!resp.IsSuccessStatusCode)
            {
                throw new InvalidOperationException($"App Insights query failed ({(int)resp.StatusCode}).");
            }

            return JsonDocument.Parse(body);
        }

        using var reqDoc = await Run(requestsKql).ConfigureAwait(false);
        using var depDoc = await Run(depsKql).ConfigureAwait(false);
        using var exDoc = await Run(exKql).ConfigureAwait(false);

        return (
            ParseRequestsFromRest(reqDoc),
            ParseDependenciesFromRest(depDoc),
            ParseExceptionsFromRest(exDoc));
    }

    private static string BuildFilter(AnalysisRequest request)
    {
        var parts = new List<string>();
        if (!string.IsNullOrWhiteSpace(request.RoleInstance))
        {
            parts.Add($"| where cloud_RoleInstance == \"{Escape(request.RoleInstance)}\"");
        }

        if (!string.IsNullOrWhiteSpace(request.UrlContains))
        {
            parts.Add($"| where url contains \"{Escape(request.UrlContains)}\"");
        }

        if (!string.IsNullOrWhiteSpace(request.NameContains))
        {
            parts.Add($"| where name contains \"{Escape(request.NameContains)}\"");
        }

        if (request.MinDurationMs is not null)
        {
            parts.Add($"| where duration >= {request.MinDurationMs.Value.ToString(System.Globalization.CultureInfo.InvariantCulture)}");
        }

        return string.Join("\n", parts);
    }

    private static string Escape(string value) => value.Replace("\"", "\\\"");

    private static IReadOnlyList<AiRequestRow> ParseRequests(LogsTable table)
    {
        var list = new List<AiRequestRow>();
        foreach (var row in table.Rows)
        {
            list.Add(new AiRequestRow
            {
                TimestampUtc = GetDate(row, table, "timestamp"),
                Id = GetString(row, table, "id") ?? Guid.NewGuid().ToString("n"),
                Name = GetString(row, table, "name") ?? "",
                Url = GetString(row, table, "url") ?? "",
                DurationMs = GetDouble(row, table, "duration"),
                ResultCode = GetString(row, table, "resultCode"),
                Success = GetBool(row, table, "success", true),
                OperationId = GetString(row, table, "operation_Id"),
                RoleInstance = GetString(row, table, "cloud_RoleInstance"),
                TenantId = EmptyToNull(GetString(row, table, "TenantId")),
                TenantCode = EmptyToNull(GetString(row, table, "TenantCode"))
            });
        }

        return list;
    }

    private static IReadOnlyList<AiDependencyRow> ParseDependencies(LogsTable table)
    {
        var list = new List<AiDependencyRow>();
        foreach (var row in table.Rows)
        {
            list.Add(new AiDependencyRow
            {
                TimestampUtc = GetDate(row, table, "timestamp"),
                Id = GetString(row, table, "id") ?? Guid.NewGuid().ToString("n"),
                Type = GetString(row, table, "type") ?? "",
                Name = GetString(row, table, "name") ?? "",
                Target = GetString(row, table, "target"),
                Data = GetString(row, table, "data"),
                DurationMs = GetDouble(row, table, "duration"),
                Success = GetBool(row, table, "success", true),
                OperationId = GetString(row, table, "operation_Id"),
                ResultCode = GetString(row, table, "resultCode")
            });
        }

        return list;
    }

    private static IReadOnlyList<AiExceptionRow> ParseExceptions(LogsTable table)
    {
        var list = new List<AiExceptionRow>();
        foreach (var row in table.Rows)
        {
            list.Add(new AiExceptionRow
            {
                TimestampUtc = GetDate(row, table, "timestamp"),
                Type = GetString(row, table, "type") ?? "Exception",
                Message = GetString(row, table, "outerMessage"),
                OperationId = GetString(row, table, "operation_Id"),
                ProblemId = GetString(row, table, "problemId")
            });
        }

        return list;
    }

    private static IReadOnlyList<AiRequestRow> ParseRequestsFromRest(JsonDocument doc)
    {
        var (cols, rows) = ReadTable(doc);
        var list = new List<AiRequestRow>();
        foreach (var row in rows)
        {
            list.Add(new AiRequestRow
            {
                TimestampUtc = GetJsonDate(row, cols, "timestamp"),
                Id = GetJsonString(row, cols, "id") ?? Guid.NewGuid().ToString("n"),
                Name = GetJsonString(row, cols, "name") ?? "",
                Url = GetJsonString(row, cols, "url") ?? "",
                DurationMs = GetJsonDouble(row, cols, "duration"),
                ResultCode = GetJsonString(row, cols, "resultCode"),
                Success = GetJsonBool(row, cols, "success", true),
                OperationId = GetJsonString(row, cols, "operation_Id"),
                RoleInstance = GetJsonString(row, cols, "cloud_RoleInstance"),
                TenantId = EmptyToNull(GetJsonString(row, cols, "TenantId")),
                TenantCode = EmptyToNull(GetJsonString(row, cols, "TenantCode"))
            });
        }

        return list;
    }

    private static IReadOnlyList<AiDependencyRow> ParseDependenciesFromRest(JsonDocument doc)
    {
        var (cols, rows) = ReadTable(doc);
        var list = new List<AiDependencyRow>();
        foreach (var row in rows)
        {
            list.Add(new AiDependencyRow
            {
                TimestampUtc = GetJsonDate(row, cols, "timestamp"),
                Id = GetJsonString(row, cols, "id") ?? Guid.NewGuid().ToString("n"),
                Type = GetJsonString(row, cols, "type") ?? "",
                Name = GetJsonString(row, cols, "name") ?? "",
                Target = GetJsonString(row, cols, "target"),
                Data = GetJsonString(row, cols, "data"),
                DurationMs = GetJsonDouble(row, cols, "duration"),
                Success = GetJsonBool(row, cols, "success", true),
                OperationId = GetJsonString(row, cols, "operation_Id"),
                ResultCode = GetJsonString(row, cols, "resultCode")
            });
        }

        return list;
    }

    private static IReadOnlyList<AiExceptionRow> ParseExceptionsFromRest(JsonDocument doc)
    {
        var (cols, rows) = ReadTable(doc);
        var list = new List<AiExceptionRow>();
        foreach (var row in rows)
        {
            list.Add(new AiExceptionRow
            {
                TimestampUtc = GetJsonDate(row, cols, "timestamp"),
                Type = GetJsonString(row, cols, "type") ?? "Exception",
                Message = GetJsonString(row, cols, "outerMessage"),
                OperationId = GetJsonString(row, cols, "operation_Id"),
                ProblemId = GetJsonString(row, cols, "problemId")
            });
        }

        return list;
    }

    private static (Dictionary<string, int> Cols, List<JsonElement[]> Rows) ReadTable(JsonDocument doc)
    {
        var tables = doc.RootElement.GetProperty("tables");
        var table = tables[0];
        var cols = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        var i = 0;
        foreach (var c in table.GetProperty("columns").EnumerateArray())
        {
            cols[c.GetProperty("name").GetString()!] = i++;
        }

        var rows = new List<JsonElement[]>();
        foreach (var r in table.GetProperty("rows").EnumerateArray())
        {
            rows.Add(r.EnumerateArray().ToArray());
        }

        return (cols, rows);
    }

    private static string? EmptyToNull(string? s) =>
        string.IsNullOrWhiteSpace(s) || s == "null" ? null : s;

    private static int IndexOf(LogsTable table, string name)
    {
        for (var i = 0; i < table.Columns.Count; i++)
        {
            if (table.Columns[i].Name.Equals(name, StringComparison.OrdinalIgnoreCase))
            {
                return i;
            }
        }

        return -1;
    }

    private static string? GetString(LogsTableRow row, LogsTable table, string name)
    {
        var i = IndexOf(table, name);
        if (i < 0 || row[i] is null) return null;
        return Convert.ToString(row[i]);
    }

    private static double GetDouble(LogsTableRow row, LogsTable table, string name)
    {
        var i = IndexOf(table, name);
        if (i < 0 || row[i] is null) return 0;
        return Convert.ToDouble(row[i]);
    }

    private static bool GetBool(LogsTableRow row, LogsTable table, string name, bool defaultValue)
    {
        var i = IndexOf(table, name);
        if (i < 0 || row[i] is null) return defaultValue;
        return Convert.ToBoolean(row[i]);
    }

    private static DateTimeOffset GetDate(LogsTableRow row, LogsTable table, string name)
    {
        var i = IndexOf(table, name);
        if (i < 0 || row[i] is null) return DateTimeOffset.MinValue;
        return row[i] switch
        {
            DateTimeOffset dto => dto.ToUniversalTime(),
            DateTime dt => new DateTimeOffset(DateTime.SpecifyKind(dt, DateTimeKind.Utc)),
            _ => DateTimeOffset.Parse(Convert.ToString(row[i])!, null, System.Globalization.DateTimeStyles.RoundtripKind).ToUniversalTime()
        };
    }

    private static string? GetJsonString(JsonElement[] row, Dictionary<string, int> cols, string name)
    {
        if (!cols.TryGetValue(name, out var i) || i >= row.Length || row[i].ValueKind is JsonValueKind.Null or JsonValueKind.Undefined)
        {
            return null;
        }

        return row[i].ToString();
    }

    private static double GetJsonDouble(JsonElement[] row, Dictionary<string, int> cols, string name)
    {
        if (!cols.TryGetValue(name, out var i) || i >= row.Length) return 0;
        return row[i].ValueKind == JsonValueKind.Number
            ? row[i].GetDouble()
            : double.TryParse(row[i].ToString(), out var d) ? d : 0;
    }

    private static bool GetJsonBool(JsonElement[] row, Dictionary<string, int> cols, string name, bool defaultValue)
    {
        if (!cols.TryGetValue(name, out var i) || i >= row.Length) return defaultValue;
        return row[i].ValueKind switch
        {
            JsonValueKind.True => true,
            JsonValueKind.False => false,
            _ => bool.TryParse(row[i].ToString(), out var b) ? b : defaultValue
        };
    }

    private static DateTimeOffset GetJsonDate(JsonElement[] row, Dictionary<string, int> cols, string name)
    {
        var s = GetJsonString(row, cols, name);
        return s is null
            ? DateTimeOffset.MinValue
            : DateTimeOffset.Parse(s, null, System.Globalization.DateTimeStyles.RoundtripKind).ToUniversalTime();
    }
}
