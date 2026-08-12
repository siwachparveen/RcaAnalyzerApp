using Engagifii.RcaAnalyzer.Domain;

namespace Engagifii.RcaAnalyzer.Tests.Fixtures;

public static class IncidentFixtures
{
    public static AnalysisDataset CrmUpdateOrderSequence()
    {
        var start = new DateTimeOffset(2026, 8, 10, 20, 12, 0, TimeSpan.Zero);
        var op1 = "crm-op-1";
        var op2 = "crm-op-2";
        var op3 = "crm-op-3";

        var requests = new List<AiRequestRow>
        {
            Req(op1, start.AddSeconds(5), "POST tenantposition/UpdateOrderSequence [api-version]", "https://crm/api/v1/tenantposition/update/sequence", 12000),
            Req(op2, start.AddSeconds(8), "POST tenantposition/UpdateOrderSequence [api-version]", "https://crm/api/v1/tenantposition/update/sequence", 15000),
            Req(op3, start.AddSeconds(10), "POST tenantposition/UpdateOrderSequence [api-version]", "https://crm/api/v1/tenantposition/update/sequence", 11000),
            // Competing: higher total duration but almost fully explained by dependencies (not the CPU driver).
            Req("people-1", start.AddSeconds(30), "POST People/NewPeoplePagingList [api-version]", "https://crm/api/v1/People/NewPeoplePagingList/", 9000, tenantId: "tenant-other"),
            Req("people-2", start.AddSeconds(35), "POST People/NewPeoplePagingList [api-version]", "https://crm/api/v1/People/NewPeoplePagingList/", 8800, tenantId: "tenant-other"),
            Req("people-3", start.AddSeconds(40), "POST People/NewPeoplePagingList [api-version]", "https://crm/api/v1/People/NewPeoplePagingList/", 8600, tenantId: "tenant-other"),
            Req("people-4", start.AddSeconds(45), "POST People/NewPeoplePagingList [api-version]", "https://crm/api/v1/People/NewPeoplePagingList/", 8200, tenantId: "tenant-other"),
            Req("people-5", start.AddSeconds(50), "POST People/NewPeoplePagingList [api-version]", "https://crm/api/v1/People/NewPeoplePagingList/", 4000, tenantId: "tenant-other"),
            Req("notify-1", start.AddSeconds(1), "GET /notify", "https://crm/notify", 180000, resultCode: "101"),
            Req("cheap-1", start.AddSeconds(2), "GET /health", "https://crm/health", 12),
            Req("cheap-2", start.AddSeconds(3), "GET /health", "https://crm/health", 10),
            Req("cheap-3", start.AddSeconds(4), "GET /health", "https://crm/health", 11),
        };

        // pad cheap calls so classifier can mark high-volume if needed
        for (var i = 0; i < 25; i++)
        {
            requests.Add(Req($"cheap-x-{i}", start.AddMilliseconds(100 * i), "GET /ping", "https://crm/ping", 8));
        }

        var deps = new List<AiDependencyRow>
        {
            Sql(op1, start.AddSeconds(5.1), "SELECT [t].[Id], [t].[Name] FROM [TenantPositionMaster] AS [t]", 400),
            Sql(op2, start.AddSeconds(8.1), "SELECT [t].[Id], [t].[Name] FROM [TenantPositionMaster] AS [t]", 450),
            Sql(op3, start.AddSeconds(10.1), "SELECT [t].[Id], [t].[Name] FROM [TenantPositionMaster] AS [t]", 420),
            // People paging: deps explain almost all duration → low unexplained %
            Sql("people-1", start.AddSeconds(30.1), "SELECT * FROM People WHERE ...", 8900),
            Sql("people-2", start.AddSeconds(35.1), "SELECT * FROM People WHERE ...", 8700),
            Sql("people-3", start.AddSeconds(40.1), "SELECT * FROM People WHERE ...", 8500),
            Sql("people-4", start.AddSeconds(45.1), "SELECT * FROM People WHERE ...", 8100),
            Sql("people-5", start.AddSeconds(50.1), "SELECT * FROM People WHERE ...", 3950),
            new AiDependencyRow
            {
                Id = "sb1",
                TimestampUtc = start.AddSeconds(5.5),
                Type = "Azure Service Bus",
                Name = "crmtenantpositioncreated",
                Target = "sb://example.servicebus.windows.net/",
                Data = "crmtenantpositioncreated",
                DurationMs = 30,
                OperationId = op1
            }
        };

        return new AnalysisDataset
        {
            Request = new AnalysisRequest
            {
                SubscriptionId = "00000000-0000-0000-0000-000000000000",
                ResourceGroup = "rg-engagifii-production",
                TargetKind = TargetKind.WebApp,
                TargetResourceIdOrName = "builtin-crm",
                StartUtc = start,
                EndUtc = start.AddMinutes(4),
                DisplayTimeZone = DisplayTimeZone.Utc
            },
            Target = new ResolvedTarget
            {
                RequestedKind = TargetKind.WebApp,
                SubscriptionId = "00000000-0000-0000-0000-000000000000",
                ResourceGroup = "rg-engagifii-production",
                PlanName = "asp-engagifii-production-crm",
                PrimaryWebAppName = "builtin-crm",
                WebAppNames = ["builtin-crm"],
                AppInsightsName = "builtin-crm"
            },
            Requests = requests,
            Dependencies = deps,
            Exceptions = [],
            Metrics =
            [
                new MetricSeries
                {
                    Name = "CpuPercentage",
                    ResourceId = "/plan/crm",
                    Points =
                    [
                        new MetricPoint { TimestampUtc = start.AddMinutes(1), Average = 40, Maximum = 92 },
                        new MetricPoint { TimestampUtc = start.AddMinutes(2), Average = 55, Maximum = 98 }
                    ]
                }
            ],
            Evidence =
            [
                new EvidenceItem { Id = "fixture-crm", Kind = "fixture", Description = "Synthetic CRM UpdateOrderSequence fixture" }
            ]
        };
    }

    public static AnalysisDataset AuthGetAllRoles()
    {
        var start = new DateTimeOffset(2026, 8, 12, 11, 49, 0, TimeSpan.Zero); // 17:19 IST
        var ops = Enumerable.Range(1, 6).Select(i => $"auth-op-{i}").ToArray();
        var requests = new List<AiRequestRow>();
        var deps = new List<AiDependencyRow>();

        for (var i = 0; i < ops.Length; i++)
        {
            var op = ops[i];
            var ts = start.AddSeconds(i * 2);
            requests.Add(Req(
                op,
                ts,
                "GET Policies/GetAllRoles",
                $"https://auth/Policies/GetAllRoles?tenantCode=productperfection",
                8000 + i * 200,
                tenantCode: null));

            // small SQL relative to request => high unexplained %
            deps.Add(Sql(op, ts.AddMilliseconds(50),
                "SELECT [r].* FROM [Roles] [r] INNER JOIN [Permissions] [p] ON ... INNER JOIN [RoleClaims] [c] ON ... INNER JOIN [TenantRoles] [t] ON ...",
                400));
            deps.Add(Sql(op, ts.AddMilliseconds(100),
                "SELECT [p].* FROM [Permissions] [p] JOIN [RolePermissions] [rp] ... JOIN [Modules] [m] ...",
                350));
            deps.Add(Sql(op, ts.AddMilliseconds(150),
                "SELECT [x].* FROM [PermissionGraph] [x] JOIN ...",
                300));
        }

        requests.Add(Req("n1", start, "GET /notify", "https://auth/notify", 120000, resultCode: "101"));

        return new AnalysisDataset
        {
            Request = new AnalysisRequest
            {
                SubscriptionId = "00000000-0000-0000-0000-000000000000",
                ResourceGroup = "rg-engagifii-production",
                TargetKind = TargetKind.AppServicePlan,
                TargetResourceIdOrName = "asp-engagifii-production-auth",
                StartUtc = start,
                EndUtc = start.AddMinutes(3),
                DisplayTimeZone = DisplayTimeZone.Ist
            },
            Target = new ResolvedTarget
            {
                RequestedKind = TargetKind.AppServicePlan,
                SubscriptionId = "00000000-0000-0000-0000-000000000000",
                ResourceGroup = "rg-engagifii-production",
                PlanName = "asp-engagifii-production-auth",
                PrimaryWebAppName = "engagifii-authpolicy",
                WebAppNames = ["engagifii-authpolicy"],
                AppInsightsName = "engagifii-authpolicy"
            },
            Requests = requests,
            Dependencies = deps,
            Exceptions =
            [
                new AiExceptionRow
                {
                    TimestampUtc = start.AddMinutes(1),
                    Type = "System.OutOfMemoryException",
                    Message = "Exception of type 'System.OutOfMemoryException' was thrown.",
                    OperationId = ops[0]
                }
            ],
            Metrics =
            [
                new MetricSeries
                {
                    Name = "CpuPercentage",
                    ResourceId = "/plan/auth",
                    Points =
                    [
                        new MetricPoint { TimestampUtc = start.AddMinutes(1), Average = 70, Maximum = 95 }
                    ]
                }
            ],
            Evidence =
            [
                new EvidenceItem { Id = "fixture-auth", Kind = "fixture", Description = "Synthetic Auth GetAllRoles fixture" }
            ]
        };
    }

    private static AiRequestRow Req(
        string op,
        DateTimeOffset ts,
        string name,
        string url,
        double duration,
        string? resultCode = "200",
        string? tenantCode = null,
        string? tenantId = null) =>
        new()
        {
            Id = op,
            OperationId = op,
            TimestampUtc = ts,
            Name = name,
            Url = url,
            DurationMs = duration,
            ResultCode = resultCode,
            Success = resultCode is null || !resultCode.StartsWith('5'),
            TenantCode = tenantCode,
            TenantId = tenantId
        };

    private static AiDependencyRow Sql(string op, DateTimeOffset ts, string data, double duration) =>
        new()
        {
            Id = Guid.NewGuid().ToString("n"),
            OperationId = op,
            TimestampUtc = ts,
            Type = "SQL",
            Name = "crmdb",
            Target = "sql",
            Data = data,
            DurationMs = duration,
            Success = true
        };
}
