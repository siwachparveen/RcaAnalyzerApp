using Engagifii.RcaAnalyzer.Web.Auth;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.OpenIdConnect;
using Microsoft.Extensions.Options;

namespace Engagifii.RcaAnalyzer.Web.Controllers;

[AllowAnonymous]
[Route("[controller]/")]
public sealed class AccountController : Controller
{
    private readonly RcaAuthenticationOptions _authOptions;

    public AccountController(IOptions<RcaAuthenticationOptions> authOptions) =>
        _authOptions = authOptions.Value;

    [HttpGet("login")]
    public IActionResult Login(string? returnUrl = null)
    {
        if (string.Equals(_authOptions.Mode, "EntraId", StringComparison.OrdinalIgnoreCase))
        {
            var redirect = string.IsNullOrWhiteSpace(returnUrl) ? "/" : returnUrl;
            return Challenge(new AuthenticationProperties { RedirectUri = redirect },
                OpenIdConnectDefaults.AuthenticationScheme);
        }

        return Redirect($"/login?returnUrl={Uri.EscapeDataString(returnUrl ?? "/")}");
    }

    [HttpPost("dev-login")]
    [IgnoreAntiforgeryToken] // Development-only path; Mode is re-checked below.
    public async Task<IActionResult> DevLogin(
        [FromForm] string displayName,
        [FromForm] string email,
        [FromForm] string? returnUrl = null)
    {
        if (!string.Equals(_authOptions.Mode, "Development", StringComparison.OrdinalIgnoreCase))
        {
            return Forbid();
        }

        if (string.IsNullOrWhiteSpace(displayName) || string.IsNullOrWhiteSpace(email))
        {
            return Redirect("/login?error=missing_fields");
        }

        try
        {
            await AuthenticationExtensions.SignInDevelopmentAsync(HttpContext, displayName, email);
        }
        catch (InvalidOperationException)
        {
            return Redirect("/login?error=disabled");
        }

        return LocalRedirect(string.IsNullOrWhiteSpace(returnUrl) ? "/" : returnUrl);
    }

    [HttpPost("logout")]
    [IgnoreAntiforgeryToken]
    public async Task<IActionResult> Logout()
    {
        await AuthenticationExtensions.SignOutAppAsync(HttpContext);
        return Redirect("/login");
    }

    [HttpGet("logout")]
    public async Task<IActionResult> LogoutGet()
    {
        await AuthenticationExtensions.SignOutAppAsync(HttpContext);
        return Redirect("/login");
    }
}
