using System.Security.Claims;
using Engagifii.RcaAnalyzer.Persistence.Entities;
using Engagifii.RcaAnalyzer.Persistence.Services;
using Engagifii.RcaAnalyzer.Web.Auth;
using Engagifii.RcaAnalyzer.Web.Configuration;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authentication.OpenIdConnect;
using Microsoft.Identity.Web;
using Microsoft.Identity.Web.UI;

namespace Engagifii.RcaAnalyzer.Web.Auth;

public static class AuthenticationExtensions
{
    public const string CookieScheme = CookieAuthenticationDefaults.AuthenticationScheme;
    public const string DevelopmentScheme = "Development";

    public static IServiceCollection AddRcaAuthentication(
        this IServiceCollection services,
        IConfiguration configuration,
        IHostEnvironment environment)
    {
        var mode = AuthenticationModes.Normalize(configuration["Authentication:Mode"]);
        if (string.IsNullOrWhiteSpace(mode))
        {
            throw new InvalidOperationException("Authentication:Mode must be set explicitly to Development or EntraId.");
        }

        if (environment.IsProduction() && AuthenticationModes.IsDevelopment(mode))
        {
            throw new InvalidOperationException(
                "Production authentication is not configured." + Environment.NewLine +
                Environment.NewLine +
                "Configure Microsoft Entra ID / OIDC before starting" + Environment.NewLine +
                "the application in Production.");
        }

        services.Configure<RcaAuthenticationOptions>(configuration.GetSection("Authentication"));

        services.AddCascadingAuthenticationState();
        services.AddHttpContextAccessor();

        if (AuthenticationModes.IsEntra(mode))
        {
            services.AddAuthentication(OpenIdConnectDefaults.AuthenticationScheme)
                .AddMicrosoftIdentityWebApp(configuration.GetSection("AzureAd"));

            services.Configure<OpenIdConnectOptions>(OpenIdConnectDefaults.AuthenticationScheme, options =>
            {
                options.Events ??= new OpenIdConnectEvents();
                var previous = options.Events.OnTokenValidated;
                options.Events.OnTokenValidated = async context =>
                {
                    if (previous is not null)
                    {
                        await previous(context);
                    }

                    await EnrichPrincipalAsync(context.HttpContext, context.Principal);
                };

                options.Events.OnRemoteFailure = async context =>
                {
                    var audit = context.HttpContext.RequestServices.GetRequiredService<IAuditService>();
                    await audit.WriteAsync(new AuditWriteRequest
                    {
                        Action = AuditActions.LoginFailure,
                        Success = false,
                        Result = "Entra ID remote failure",
                        // Never persist raw IdP exception text (may contain tokens or URLs with secrets).
                        Details = "OIDC remote authentication failed",
                        UserAgent = context.HttpContext.Request.Headers.UserAgent.ToString()
                    });
                    context.Response.Redirect("/login?error=auth_failed");
                    context.HandleResponse();
                };
            });

            services.AddControllersWithViews()
                .AddMicrosoftIdentityUI();
            services.AddRazorPages();
        }
        else
        {
            services.AddAuthentication(CookieScheme)
                .AddCookie(CookieScheme, options =>
                {
                    options.LoginPath = "/login";
                    options.AccessDeniedPath = "/access-denied";
                    options.SlidingExpiration = true;
                    options.ExpireTimeSpan = TimeSpan.FromHours(8);
                    options.Cookie.Name = "RcaAnalyzer.Auth";
                    options.Cookie.HttpOnly = true;
                    options.Cookie.SecurePolicy = CookieSecurePolicy.SameAsRequest;
                });

            services.AddControllers();
        }

        services.AddAuthorization(options =>
        {
            options.AddPolicy(AuthPolicies.Authenticated, p => p.RequireAuthenticatedUser());
            options.AddPolicy(AuthPolicies.CanRunAnalysis, p =>
                p.RequireAssertion(ctx => HasAppRole(ctx.User, AppRoles.Engineer)));
            options.AddPolicy(AuthPolicies.CanSaveReports, p =>
                p.RequireAssertion(ctx => HasAppRole(ctx.User, AppRoles.Engineer)));
            options.AddPolicy(AuthPolicies.CanExport, p =>
                p.RequireAssertion(ctx => HasAppRole(ctx.User, AppRoles.Engineer)));
            options.AddPolicy(AuthPolicies.CanManageAzureConnections, p =>
                p.RequireAssertion(ctx => HasAppRole(ctx.User, AppRoles.Administrator)));
            options.AddPolicy(AuthPolicies.CanViewAudit, p =>
                p.RequireAssertion(ctx => HasAppRole(ctx.User, AppRoles.Administrator)));
            options.AddPolicy(AuthPolicies.CanManageUsers, p =>
                p.RequireAssertion(ctx => HasAppRole(ctx.User, AppRoles.Administrator)));
            options.FallbackPolicy = options.GetPolicy(AuthPolicies.Authenticated);
        });

        return services;
    }

    public static async Task SignInDevelopmentAsync(HttpContext http, string displayName, string email)
    {
        var users = http.RequestServices.GetRequiredService<IUserDirectory>();
        var audit = http.RequestServices.GetRequiredService<IAuditService>();

        var subject = $"dev:{email.Trim().ToLowerInvariant()}";
        var user = await users.UpsertFromClaimsAsync(
            subject,
            email.Trim(),
            displayName.Trim(),
            "Development");

        if (user.Role == AppRoles.Administrator)
        {
            var envAccess = http.RequestServices.GetRequiredService<IEnvironmentAccessService>();
            await envAccess.BootstrapAdminEnvironmentsAsync(user.Id);
        }

        if (user.IsDisabled)
        {
        await audit.WriteAsync(new AuditWriteRequest
        {
            Action = AuditActions.LoginFailure,
            UserDisplayName = displayName,
            Success = false,
            Result = "User disabled",
            IpAddress = http.Connection.RemoteIpAddress?.ToString(),
            UserAgent = TruncateUserAgent(http)
        });
            throw new InvalidOperationException("This account is disabled.");
        }

        var claims = BuildClaims(user);
        var identity = new ClaimsIdentity(claims, CookieScheme);
        var principal = new ClaimsPrincipal(identity);

        await http.SignInAsync(CookieScheme, principal, new AuthenticationProperties
        {
            IsPersistent = true,
            ExpiresUtc = DateTimeOffset.UtcNow.AddHours(8)
        });

        await audit.WriteAsync(new AuditWriteRequest
        {
            UserId = user.Id,
            UserDisplayName = user.DisplayName,
            Action = AuditActions.Login,
            Success = true,
            Result = "Development",
            IpAddress = http.Connection.RemoteIpAddress?.ToString(),
            UserAgent = TruncateUserAgent(http)
        });
    }

    public static async Task SignOutAppAsync(HttpContext http)
    {
        var audit = http.RequestServices.GetRequiredService<IAuditService>();
        var userId = http.User.FindFirstValue(ClaimTypesEx.AppUserId);
        var name = http.User.Identity?.Name;

        await audit.WriteAsync(new AuditWriteRequest
        {
            UserId = Guid.TryParse(userId, out var id) ? id : null,
            UserDisplayName = name,
            Action = AuditActions.Logout,
            Success = true,
            IpAddress = http.Connection.RemoteIpAddress?.ToString(),
            UserAgent = TruncateUserAgent(http)
        });

        await http.SignOutAsync(CookieScheme);
        try
        {
            await http.SignOutAsync(OpenIdConnectDefaults.AuthenticationScheme);
        }
        catch
        {
            // OIDC scheme may not be registered in Development mode.
        }
    }

    private static async Task EnrichPrincipalAsync(HttpContext http, ClaimsPrincipal? principal)
    {
        if (principal?.Identity is not ClaimsIdentity identity || !identity.IsAuthenticated)
        {
            return;
        }

        var users = http.RequestServices.GetRequiredService<IUserDirectory>();
        var audit = http.RequestServices.GetRequiredService<IAuditService>();

        var subject = principal.FindFirstValue(ClaimTypes.NameIdentifier)
            ?? principal.FindFirstValue("oid")
            ?? principal.FindFirstValue("sub")
            ?? throw new InvalidOperationException("Missing subject claim.");
        var email = principal.FindFirstValue(ClaimTypes.Email)
            ?? principal.FindFirstValue("preferred_username")
            ?? principal.FindFirstValue("upn")
            ?? $"{subject}@unknown";
        var name = principal.FindFirstValue("name")
            ?? principal.FindFirstValue(ClaimTypes.Name)
            ?? email;
        var org = principal.FindFirstValue("tid");

        var user = await users.UpsertFromClaimsAsync(subject, email, name, "Microsoft Entra ID", org);
        if (user.Role == AppRoles.Administrator)
        {
            var envAccess = http.RequestServices.GetRequiredService<IEnvironmentAccessService>();
            await envAccess.BootstrapAdminEnvironmentsAsync(user.Id);
        }

        if (user.IsDisabled)
        {
            await audit.WriteAsync(new AuditWriteRequest
            {
                UserId = user.Id,
                UserDisplayName = user.DisplayName,
                Action = AuditActions.LoginFailure,
                Success = false,
                Result = "User disabled",
                IpAddress = http.Connection.RemoteIpAddress?.ToString(),
                UserAgent = TruncateUserAgent(http)
            });
            throw new InvalidOperationException("This account is disabled.");
        }

        foreach (var claim in BuildClaims(user))
        {
            if (!identity.HasClaim(claim.Type, claim.Value))
            {
                identity.AddClaim(claim);
            }
        }

        await audit.WriteAsync(new AuditWriteRequest
        {
            UserId = user.Id,
            UserDisplayName = user.DisplayName,
            Action = AuditActions.Login,
            Success = true,
            Result = "Microsoft Entra ID",
            IpAddress = http.Connection.RemoteIpAddress?.ToString(),
            UserAgent = TruncateUserAgent(http)
        });
    }

    private static string? TruncateUserAgent(HttpContext http)
    {
        var ua = http.Request.Headers.UserAgent.ToString();
        return string.IsNullOrWhiteSpace(ua) ? null : ua;
    }

    private static List<Claim> BuildClaims(AppUser user) =>
    [
        new(ClaimTypes.NameIdentifier, user.ExternalSubjectId),
        new(ClaimTypes.Name, user.DisplayName),
        new(ClaimTypes.Email, user.Email),
        new(ClaimTypes.Role, user.Role),
        new(ClaimTypesEx.AppUserId, user.Id.ToString()),
        new(ClaimTypesEx.AppRole, user.Role)
    ];

    private static bool HasAppRole(ClaimsPrincipal user, string minimumRole)
    {
        var role = user.FindFirstValue(ClaimTypesEx.AppRole)
            ?? user.FindFirstValue(ClaimTypes.Role);
        return AuthPolicies.RoleAtLeast(role, minimumRole);
    }
}

public sealed class RcaAuthenticationOptions
{
    /// <summary>Must be set explicitly: Development | EntraId</summary>
    public string Mode { get; set; } = string.Empty;
}
