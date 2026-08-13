using Engagifii.RcaAnalyzer.Azure;
using Engagifii.RcaAnalyzer.Persistence;
using Engagifii.RcaAnalyzer.Web.Auth;
using Engagifii.RcaAnalyzer.Web.Components;
using Engagifii.RcaAnalyzer.Web.Configuration;
using Engagifii.RcaAnalyzer.Web.Services;
using Engagifii.RcaAnalyzer.Web.Screenshot;
using Engagifii.RcaAnalyzer.Web.Startup;

var builder = WebApplication.CreateBuilder(args);

// Fail fast before DI wiring when Production is misconfigured.
ProductionConfigurationValidator.ValidateAndThrow(builder.Environment, builder.Configuration);

builder.Services.Configure<DatabaseOptions>(builder.Configuration.GetSection(DatabaseOptions.SectionName));
builder.Services.Configure<Engagifii.RcaAnalyzer.Web.Configuration.DataProtectionOptions>(
    builder.Configuration.GetSection(Engagifii.RcaAnalyzer.Web.Configuration.DataProtectionOptions.SectionName));

builder.Services.AddRazorComponents()
    .AddInteractiveServerComponents();

builder.Services.AddRcaDataProtection(builder.Configuration, builder.Environment);
builder.Services.AddRcaAnalyzer(builder.Configuration);

// Local SQLite path default when ConnectionString not fully specified for Sqlite.
if (string.Equals(builder.Configuration["Database:Provider"], "Sqlite", StringComparison.OrdinalIgnoreCase) &&
    string.IsNullOrWhiteSpace(builder.Configuration["Database:ConnectionString"]))
{
    var dbPath = Path.Combine(builder.Environment.ContentRootPath, "App_Data", "rca-analyzer.db");
    Directory.CreateDirectory(Path.GetDirectoryName(dbPath)!);
    builder.Configuration["Database:ConnectionString"] = $"Data Source={dbPath}";
}

builder.Services.AddRcaPersistence(builder.Configuration);
builder.Services.AddRcaAuthentication(builder.Configuration, builder.Environment);
builder.Services.AddScreenshotAnalysis(builder.Configuration);
builder.Services.AddScoped<RcaSessionState>();
builder.Services.AddScoped<CurrentUserService>();
builder.Services.AddScoped<AzureConnectionManager>();
builder.Services.AddScoped<AnalysisAuthorizationService>();

builder.Services.AddHealthChecks()
    .AddDbContextCheck<RcaDbContext>("database");

var app = builder.Build();

StartupDiagnostics.LogSafeStartupConfiguration(
    app.Logger,
    app.Environment,
    app.Configuration);

await app.Services.InitializeRcaDatabaseAsync(app.Environment.IsProduction());

if (!app.Environment.IsDevelopment())
{
    app.UseExceptionHandler("/Error", createScopeForErrors: true);
    app.UseHsts();
}

app.UseHttpsRedirection();
app.UseStaticFiles();
app.UseAuthentication();
app.UseAuthorization();
app.UseAntiforgery();

app.MapControllers();
if (AuthenticationModes.IsEntra(app.Configuration["Authentication:Mode"]))
{
    app.MapRazorPages();
}

app.MapHealthChecks("/health", SafeHealthChecks.CreateSafeOptions()).AllowAnonymous();
app.MapHealthChecks("/health/ready", SafeHealthChecks.CreateSafeOptions(
    check => check.Tags.Contains("ready") || check.Name == "database")).AllowAnonymous();

app.MapRazorComponents<App>()
    .AddInteractiveServerRenderMode();

app.Run();

public partial class Program;
