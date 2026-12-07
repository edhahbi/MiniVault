using System.Security.Claims;
using MiniVault.Coordinator.Api.Common;
using MiniVault.Coordinator.Application.Auth;
using MiniVault.Protocol.Contracts;

namespace MiniVault.Coordinator.Api.Endpoints;

public static class AuthEndpoints
{
    public static IEndpointRouteBuilder MapAuthEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/auth").WithTags("Auth");

        group.MapPost("/register", async (
                RegisterRequest request,
                AuthService auth,
                CancellationToken cancellationToken) =>
            {
                var result = await auth.RegisterAsync(request, cancellationToken);
                return result.ToHttpResult(value =>
                    Results.Created($"/api/users/{value.User.Id}", value));
            })
            .AllowAnonymous()
            .RequireRateLimiting("auth");

        group.MapPost("/login", async (
                LoginRequest request,
                AuthService auth,
                CancellationToken cancellationToken) =>
            {
                var result = await auth.LoginAsync(request, cancellationToken);
                return result.ToHttpResult();
            })
            .AllowAnonymous()
            .RequireRateLimiting("auth");

        group.MapGet("/me", (ClaimsPrincipal user) =>
                TypedResults.Ok(new UserInfoResponse(
                    user.GetUserId(),
                    user.GetUsername(),
                    user.IsAdmin())))
            .RequireAuthorization();

        return app;
    }
}
