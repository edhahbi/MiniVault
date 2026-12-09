using System.Security.Claims;

using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;

using MiniVault.Coordinator.Application.Auth;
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
                    var errorUrl = IsLocalUrl(returnUrl)
                        ? $"/login?error=invalid&returnUrl={Uri.EscapeDataString(returnUrl)}"
                        : "/login?error=invalid";
                    return Results.Redirect(errorUrl);
                }

                await SignInAsync(context, result.Value.User, timeProvider);

                var target = IsLocalUrl(returnUrl) ? returnUrl : "/admin";
                return Results.Redirect(target);
            })
            .AllowAnonymous()
            .RequireRateLimiting("auth")
            .DisableAntiforgery();

        app.MapPost("/auth/register", async (
                HttpContext context,
                AuthService auth,
                TimeProvider timeProvider,
                CancellationToken cancellationToken) =>
            {
                var form = await context.Request.ReadFormAsync(cancellationToken);
                var username = form["username"].ToString();
                var password = form["password"].ToString();
                var confirmPassword = form["confirmPassword"].ToString();

                if (!string.Equals(password, confirmPassword, StringComparison.Ordinal))
                {
                    return Results.Redirect("/register?error=mismatch");
                }

                var result = await auth.RegisterAsync(
                    new RegisterRequest(username, password),
                    cancellationToken);

                if (!result.IsSuccess || result.Value is null)
                {
                    var error = result.Error?.Code switch
                    {
                        "auth.username-taken" => "taken",
                        "auth.invalid-username" => "username",
                        "auth.invalid-password" => "password",
                        _ => "invalid",
                    };

                    return Results.Redirect($"/register?error={error}");
                }

                await SignInAsync(context, result.Value.User, timeProvider);
                return Results.Redirect("/admin");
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

    private static async Task SignInAsync(
        HttpContext context,
        UserInfoResponse user,
        TimeProvider timeProvider)
    {
        var claims = new List<Claim>
        {
            new(ClaimTypes.NameIdentifier, user.Id.ToString("D")),
            new(ClaimTypes.Name, user.Username),
        };

        if (user.IsAdmin)
        {
            claims.Add(new Claim(ClaimTypes.Role, "Admin"));
        }

        var identity = new ClaimsIdentity(claims, CookieAuthenticationDefaults.AuthenticationScheme);
        await context.SignInAsync(
            CookieAuthenticationDefaults.AuthenticationScheme,
            new ClaimsPrincipal(identity),
            new AuthenticationProperties
            {
                IsPersistent = true,
                ExpiresUtc = timeProvider.GetUtcNow().AddHours(8),
            });
    }

    private static bool IsLocalUrl(string? url) =>
        !string.IsNullOrWhiteSpace(url)
        && url.StartsWith('/', StringComparison.Ordinal)
        && !url.StartsWith("//", StringComparison.Ordinal)
        && !url.StartsWith("/\\", StringComparison.Ordinal);
}