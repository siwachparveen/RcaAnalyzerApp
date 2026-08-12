using System.CommandLine;
using Azure.ResourceManager.AppService;
using Engagifii.RcaAnalyzer.Application;
using Engagifii.RcaAnalyzer.Application.Configuration;
using Engagifii.RcaAnalyzer.Azure;
using Engagifii.RcaAnalyzer.Domain;
using Engagifii.RcaAnalyzer.Reporting;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

var subscriptionOption = new Option<string?>("--subscription", "Azure subscription ID");
var rgOption = new Option<string?>("--rg", "Resource group name");
var planOption = new Option<string?>("--plan", "App Service Plan name or resource ID");
var appOption = new Option<string?>("--app", "Web App name or resource ID");
var aiOption = new Option<string?>("--ai", "Application Insights name, appId, or resource ID");
var fromOption = new Option<string>("--from", "Start datetime (local to --tz, or ISO with Z/offset)") { IsRequired = true };
var toOption = new Option<string>("--to", "End datetime (local to --tz, or ISO with Z/offset)") { IsRequired = true };
var tzOption = new Option<string>("--tz", () => "UTC", "Display/input timezone: UTC or IST");
var outOption = new Option<string>("--out", () => "./reports/rca.md", "Output path (.md or .json)");
var urlContainsOption = new Option<string?>("--url-contains", "Optional URL filter");
var nameContainsOption = new Option<string?>("--name-contains", "Optional request name filter");
var minDurationOption = new Option<double?>("--min-duration-ms", "Optional minimum request duration filter");

var analyzeCommand = new Command("analyze", "Run CPU/memory spike RCA for a time window")
{
    subscriptionOption, rgOption, planOption, appOption, aiOption,
    fromOption, toOption, tzOption, outOption,
    urlContainsOption, nameContainsOption, minDurationOption
};

analyzeCommand.SetHandler(async (context) =>
{
    var subscription = context.ParseResult.GetValueForOption(subscriptionOption);
    var rg = context.ParseResult.GetValueForOption(rgOption);
    var plan = context.ParseResult.GetValueForOption(planOption);
    var app = context.ParseResult.GetValueForOption(appOption);
    var ai = context.ParseResult.GetValueForOption(aiOption);
    var from = context.ParseResult.GetValueForOption(fromOption)!;
    var to = context.ParseResult.GetValueForOption(toOption)!;
    var tz = context.ParseResult.GetValueForOption(tzOption)!;
    var output = context.ParseResult.GetValueForOption(outOption)!;
    var urlContains = context.ParseResult.GetValueForOption(urlContainsOption);
    var nameContains = context.ParseResult.GetValueForOption(nameContainsOption);
    var minDuration = context.ParseResult.GetValueForOption(minDurationOption);

    var sp = BuildServices();
    var options = sp.GetRequiredService<IOptions<RcaAnalyzerOptions>>().Value;
    subscription ??= options.DefaultSubscriptionId;
    rg ??= options.DefaultResourceGroup;

    if (string.IsNullOrWhiteSpace(subscription))
    {
        throw new InvalidOperationException("Provide --subscription or DefaultSubscriptionId in appsettings.json.");
    }

    var targetCount = (plan is null ? 0 : 1) + (app is null ? 0 : 1) + (ai is null ? 0 : 1);
    if (targetCount != 1)
    {
        throw new InvalidOperationException("Specify exactly one of --plan, --app, or --ai.");
    }

    var displayTz = TimeZoneUtil.ParseDisplayTimeZone(tz);
    var startUtc = TimeZoneUtil.ParseToUtc(from, displayTz);
    var endUtc = TimeZoneUtil.ParseToUtc(to, displayTz);

    foreach (var warning in TimeZoneUtil.BuildTimezoneWarnings(from, to, displayTz, startUtc, endUtc))
    {
        Console.Error.WriteLine($"WARN: {warning}");
    }

    var request = new AnalysisRequest
    {
        SubscriptionId = subscription,
        ResourceGroup = rg,
        TargetKind = plan is not null ? TargetKind.AppServicePlan
            : app is not null ? TargetKind.WebApp
            : TargetKind.AppInsights,
        TargetResourceIdOrName = plan ?? app ?? ai!,
        StartUtc = startUtc,
        EndUtc = endUtc,
        DisplayTimeZone = displayTz,
        UrlContains = urlContains,
        NameContains = nameContains,
        MinDurationMs = minDuration
    };

    var orchestrator = sp.GetRequiredService<AnalysisOrchestrator>();
    Console.Error.WriteLine("Running analysis (DefaultAzureCredential)...");
    var report = await orchestrator.AnalyzeAsync(request, context.GetCancellationToken()).ConfigureAwait(false);

    var exporter = ReportExporterFactory.ForPath(output);
    await exporter.ExportAsync(report, output, context.GetCancellationToken()).ConfigureAwait(false);
    Console.WriteLine($"Wrote {Path.GetFullPath(output)}");
    Console.WriteLine(report.FinalConclusion);
});

var listCommand = new Command("list-resources", "List allow-listed plans/apps/AI in a resource group")
{
    subscriptionOption, rgOption
};

listCommand.SetHandler(async (context) =>
{
    var subscription = context.ParseResult.GetValueForOption(subscriptionOption);
    var rg = context.ParseResult.GetValueForOption(rgOption);
    var sp = BuildServices();
    var options = sp.GetRequiredService<IOptions<RcaAnalyzerOptions>>().Value;
    subscription ??= options.DefaultSubscriptionId;
    rg ??= options.DefaultResourceGroup;
    if (string.IsNullOrWhiteSpace(subscription) || string.IsNullOrWhiteSpace(rg))
    {
        throw new InvalidOperationException("Provide --subscription and --rg (or defaults in appsettings.json).");
    }

    var catalog = await sp.GetRequiredService<IAzureResourceBrowser>()
        .ListAsync(subscription, rg, context.GetCancellationToken())
        .ConfigureAwait(false);

    Console.WriteLine($"Resource group: {rg}");
    Console.WriteLine("App Service Plans:");
    foreach (var plan in catalog.Plans)
    {
        Console.WriteLine($"  - {plan.Name}");
    }

    Console.WriteLine("Web Apps:");
    foreach (var site in catalog.WebApps)
    {
        Console.WriteLine($"  - {site.Name}");
    }

    Console.WriteLine("Known App Insights mappings (config):");
    foreach (var ai in catalog.AppInsights)
    {
        Console.WriteLine($"  - {ai.Display}");
    }

    foreach (var w in catalog.Warnings)
    {
        Console.Error.WriteLine($"WARN: {w}");
    }
});

var root = new RootCommand("Engagifii Runtime Spike RCA Analyzer (CLI MVP)")
{
    analyzeCommand,
    listCommand
};

return await root.InvokeAsync(args);

static ServiceProvider BuildServices()
{
    var config = new ConfigurationBuilder()
        .SetBasePath(AppContext.BaseDirectory)
        .AddJsonFile("appsettings.json", optional: true)
        .AddJsonFile("appsettings.Local.json", optional: true)
        .AddEnvironmentVariables("RCA_")
        .Build();

    var services = new ServiceCollection();
    services.AddLogging(b => b.AddSimpleConsole(o =>
    {
        o.SingleLine = true;
        o.TimestampFormat = "HH:mm:ss ";
    }).SetMinimumLevel(LogLevel.Information));
    services.AddRcaAnalyzer(config);
    return services.BuildServiceProvider();
}
