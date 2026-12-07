using System.Security.Claims;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using MiniVault.Coordinator.Application.Auth;
using MiniVault.Coordinator.Security;
using MiniVault.Protocol.Contracts;

namespace MiniVault.Coordinator.Api.Endpoints;

public static class DashboardAuthEndpoints
{
    public static IEndpointRouteBuilder MapDashboardAuthEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapPost("/auth/login", async (
                HttpContext context,
                AuthService auth,
                TimeProvider timeProvider,
                CancellationToken cancellationToken) =>
            {
                var form = await context.Request.ReadFormAsync(cancellationToken);
                var username = form["username"].ToString();
                var password = form["password"].ToString();
                var returnUrl = form["returnUrl"].ToString();

                var result = await auth.LoginAsync(
                    new LoginRequest(username, password),
                    cancellationToken);

                if (!result.IsSuccess || result.Value is null)
                {
                    return Results.Redirect("/login?error=invalid");
                }

                var user = result.Value.User;
                if (!user.IsAdmin)
                {
                    return Results.Redirect("/login?error=forbidden");
                }

                var claims = new[]
                {
                    new Claim(ClaimTypes.NameIdentifier, user.Id.ToString("D")),
                    new Claim(ClaimTypes.Name, user.Username),
                    new Claim(ClaimTypes.Role, "Admin"),
                };

                var identity = new ClaimsIdentity(claims, CookieAuthenticationDefaults.AuthenticationScheme);
                await context.SignInAsync(
                    CookieAuthenticationDefaults.AuthenticationScheme,
                    new ClaimsPrincipal(identity),
                    new AuthenticationProperties
                    {
                        IsPersistent = true,
                        ExpiresUtc = timeProvider.GetUtcNow().AddHours(8),
                    });

                var target = IsLocalUrl(returnUrl) ? returnUrl : "/";
                return Results.Redirect(target);
            })
            .AllowAnonymous()
            .RequireRateLimiting("auth")
            .DisableAntiforgery();

        app.MapPost("/auth/logout", async (HttpContext context) =>
            {
                await context.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
                return Results.Redirect("/login");
            })
            .RequireAuthorization();

        return app;
    }

    private static bool IsLocalUrl(string? url) =>
        !string.IsNullOrWhiteSpace(url)
        && url.StartsWith('/', StringComparison.Ordinal)
        && !url.StartsWith("//", StringComparison.Ordinal)
        && !url.StartsWith("/\\", StringComparison.Ordinal);
}
