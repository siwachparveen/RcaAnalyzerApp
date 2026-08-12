using Engagifii.RcaAnalyzer.Azure;
using Engagifii.RcaAnalyzer.Persistence;
using Engagifii.RcaAnalyzer.Web.Auth;
using Engagifii.RcaAnalyzer.Web.Components;
using Engagifii.RcaAnalyzer.Web.Services;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddRazorComponents()
    .AddInteractiveServerComponents();

builder.Services.AddDataProtection();
builder.Services.AddRcaAnalyzer(builder.Configuration);

var dbPath = Path.Combine(builder.Environment.ContentRootPath, "App_Data", "rca-analyzer.db");
Directory.CreateDirectory(Path.GetDirectoryName(dbPath)!);
builder.Services.AddRcaPersistence($"Data Source={dbPath}");

builder.Services.AddRcaAuthentication(builder.Configuration);
builder.Services.AddScoped<RcaSessionState>();
builder.Services.AddScoped<CurrentUserService>();
builder.Services.AddScoped<AzureConnectionManager>();

var app = builder.Build();

await app.Services.InitializeRcaDatabaseAsync();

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
if (string.Equals(
        app.Configuration["Authentication:Mode"],
        "EntraId",
        StringComparison.OrdinalIgnoreCase))
{
    app.MapRazorPages();
}

app.MapRazorComponents<App>()
    .AddInteractiveServerRenderMode();

app.Run();

public partial class Program;
