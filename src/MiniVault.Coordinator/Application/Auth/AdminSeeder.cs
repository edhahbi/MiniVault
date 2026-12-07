using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using MiniVault.Coordinator.Application.Common;
using MiniVault.Coordinator.Configuration;
using MiniVault.Coordinator.Domain.Files;
using MiniVault.Coordinator.Domain.Users;
using MiniVault.Coordinator.Infrastructure.Persistence;

namespace MiniVault.Coordinator.Application.Auth;

public sealed class AdminSeeder(
    IDbContextFactory<CoordinatorDbContext> dbFactory,
    IPasswordHasher<User> passwordHasher,
    IOptions<AdminOptions> options,
    TimeProvider timeProvider,
    ILogger<AdminSeeder> logger)
{
    public async Task SeedAsync(CancellationToken cancellationToken)
    {
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);

        var existingAdmin = await db.Users.FirstOrDefaultAsync(u => u.IsAdmin, cancellationToken);
        if (existingAdmin is not null)
        {
            await EnsureRootAsync(db, existingAdmin.Id, timeProvider.GetUtcNow(), cancellationToken);
            return;
        }

        var admin = options.Value;
        var username = admin.Username.Trim();
        if (!Validation.IsValidUsername(username) || !Validation.IsValidPassword(admin.Password))
        {
            throw new InvalidOperationException(
                "Admin credentials are invalid. Configure Admin:Username and Admin:Password.");
        }

        var now = timeProvider.GetUtcNow();
        var user = new User
        {
            Username = username,
            NormalizedUsername = Validation.NormalizeUsername(username),
            IsAdmin = true,
            CreatedAt = now,
        };
        user.PasswordHash = passwordHasher.HashPassword(user, admin.Password);

        db.Users.Add(user);
        db.DirectoryEntries.Add(new DirectoryEntry
        {
            OwnerId = user.Id,
            ParentDirectoryId = null,
            Name = VaultPath.Root,
            CreatedAt = now,
        });

        await db.SaveChangesAsync(cancellationToken);
        CoordinatorLog.AdminSeeded(logger, user.Id);
    }

    private static async Task EnsureRootAsync(
        CoordinatorDbContext db,
        Guid ownerId,
        DateTimeOffset now,
        CancellationToken cancellationToken)
    {
        var rootExists = await db.DirectoryEntries.AnyAsync(
            d => d.OwnerId == ownerId && d.ParentDirectoryId == null,
            cancellationToken);

        if (!rootExists)
        {
            db.DirectoryEntries.Add(new DirectoryEntry
            {
                OwnerId = ownerId,
                ParentDirectoryId = null,
                Name = VaultPath.Root,
                CreatedAt = now,
            });
            await db.SaveChangesAsync(cancellationToken);
        }
    }
}
