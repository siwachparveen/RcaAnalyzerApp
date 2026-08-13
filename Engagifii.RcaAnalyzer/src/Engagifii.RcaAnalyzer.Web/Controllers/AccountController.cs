using Engagifii.RcaAnalyzer.Web.Auth;
using Engagifii.RcaAnalyzer.Web.Configuration;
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
    private readonly IHostEnvironment _environment;

    public AccountController(IOptions<RcaAuthenticationOptions> authOptions, IHostEnvironment environment)
    {
        _authOptions = authOptions.Value;
        _environment = environment;
    }

    [HttpGet("login")]
    public IActionResult Login(string? returnUrl = null)
    {
        if (AuthenticationModes.IsEntra(_authOptions.Mode))
        {
            var redirect = string.IsNullOrWhiteSpace(returnUrl) ? "/" : returnUrl;
            return Challenge(new AuthenticationProperties { RedirectUri = redirect },
                OpenIdConnectDefaults.AuthenticationScheme);
        }

        return Redirect($"/login?returnUrl={Uri.EscapeDataString(returnUrl ?? "/")}");
    }

    [HttpPost("dev-login")]
    [IgnoreAntiforgeryToken]
    public async Task<IActionResult> DevLogin(
        [FromForm] string displayName,
        [FromForm] string email,
        [FromForm] string? returnUrl = null)
    {
        if (_environment.IsProduction() || !AuthenticationModes.IsDevelopment(_authOptions.Mode))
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
