using System.Text.Json;
using Engagifii.RcaAnalyzer.Persistence;
using Engagifii.RcaAnalyzer.Web.Auth;
using Engagifii.RcaAnalyzer.Web.Configuration;
using Engagifii.RcaAnalyzer.Web.Startup;
using Microsoft.AspNetCore.Diagnostics.HealthChecks;
using Microsoft.Extensions.Diagnostics.HealthChecks;

namespace Engagifii.RcaAnalyzer.Web.Startup;

public static class SafeHealthChecks
{
    public static HealthCheckOptions CreateSafeOptions(Func<HealthCheckRegistration, bool>? predicate = null) =>
        new()
        {
            Predicate = predicate,
            ResponseWriter = WriteSafeAsync,
            AllowCachingResponses = false
        };

    public static async Task WriteSafeAsync(HttpContext context, HealthReport report)
    {
        context.Response.ContentType = "application/json; charset=utf-8";
        // Never include exception text, connection strings, or dependency details.
        var payload = new
        {
            status = report.Status.ToString(),
            checks = report.Entries.ToDictionary(
                e => e.Key,
                e => e.Value.Status.ToString())
        };

        await context.Response.WriteAsync(JsonSerializer.Serialize(payload));
    }
}
