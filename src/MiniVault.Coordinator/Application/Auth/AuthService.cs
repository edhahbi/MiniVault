using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

using MiniVault.Coordinator.Application.Common;
using MiniVault.Coordinator.Domain.Files;
using MiniVault.Coordinator.Domain.Users;
using MiniVault.Coordinator.Infrastructure.Persistence;
using MiniVault.Protocol.Contracts;

namespace MiniVault.Coordinator.Application.Auth;

public sealed class AuthService(
    IDbContextFactory<CoordinatorDbContext> dbFactory,
    IPasswordHasher<User> passwordHasher,
    TokenService tokens,
    TimeProvider timeProvider,
    ILogger<AuthService> logger)
{
    public async Task<ServiceResult<AuthResponse>> RegisterAsync(
        RegisterRequest request,
        CancellationToken cancellationToken)
    {
        var username = request.Username?.Trim() ?? string.Empty;
        if (!Validation.IsValidUsername(username))
        {
            return ServiceResult<AuthResponse>.Fail(
                "auth.invalid-username",
                "Username must be 3-32 characters and contain only letters, digits, '.', '_' or '-'.",
                400);
        }

        if (!Validation.IsValidPassword(request.Password))
        {
            return ServiceResult<AuthResponse>.Fail(
                "auth.invalid-password",
                "Password must be 8-128 characters.",
                400);
        }

        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);

        var normalized = Validation.NormalizeUsername(username);
        if (await db.Users.AnyAsync(u => u.NormalizedUsername == normalized, cancellationToken))
        {
            return ServiceResult<AuthResponse>.Fail(
                "auth.username-taken",
                "That username is already registered.",
                409);
        }

        var now = timeProvider.GetUtcNow();
        var user = new User
        {
            Username = username,
            NormalizedUsername = normalized,
            CreatedAt = now,
        };
        user.PasswordHash = passwordHasher.HashPassword(user, request.Password);

        db.Users.Add(user);
        db.DirectoryEntries.Add(new DirectoryEntry
        {
            OwnerId = user.Id,
            ParentDirectoryId = null,
            Name = VaultPath.Root,
            CreatedAt = now,
        });

        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException)
        {
            return ServiceResult<AuthResponse>.Fail(
                "auth.username-taken",
                "That username is already registered.",
                409);
        }

        CoordinatorLog.UserRegistered(logger, user.Id);
        return ServiceResult<AuthResponse>.Ok(tokens.Create(user));
    }

    public async Task<ServiceResult<AuthResponse>> LoginAsync(
        LoginRequest request,
        CancellationToken cancellationToken)
    {
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);

        var normalized = Validation.NormalizeUsername(request.Username?.Trim() ?? string.Empty);
        var user = await db.Users.FirstOrDefaultAsync(
            u => u.NormalizedUsername == normalized,
            cancellationToken);

        if (user is null)
        {
            return ServiceResult<AuthResponse>.Fail(
                "auth.invalid-credentials",
                "Invalid username or password.",
                401);
        }

        var verification = passwordHasher.VerifyHashedPassword(user, user.PasswordHash, request.Password);
        if (verification == PasswordVerificationResult.Failed)
        {
            return ServiceResult<AuthResponse>.Fail(
                "auth.invalid-credentials",
                "Invalid username or password.",
                401);
        }

        if (verification == PasswordVerificationResult.SuccessRehashNeeded)
        {
            user.PasswordHash = passwordHasher.HashPassword(user, request.Password);
            await db.SaveChangesAsync(cancellationToken);
        }

        return ServiceResult<AuthResponse>.Ok(tokens.Create(user));
    }
}