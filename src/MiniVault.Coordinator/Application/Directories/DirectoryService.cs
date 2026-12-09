using Microsoft.EntityFrameworkCore;

using MiniVault.Coordinator.Application.Common;
using MiniVault.Coordinator.Domain.Files;
using MiniVault.Coordinator.Infrastructure.Persistence;
using MiniVault.Protocol.Contracts;

namespace MiniVault.Coordinator.Application.Directories;

public sealed class DirectoryService(
    IDbContextFactory<CoordinatorDbContext> dbFactory,
    TimeProvider timeProvider)
{
    public async Task<ServiceResult<DirectoryResponse>> CreateAsync(
        Guid ownerId,
        CreateDirectoryRequest request,
        CancellationToken cancellationToken)
    {
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);

        var root = await GetRootAsync(db, ownerId, cancellationToken);
        if (root is null)
        {
            return ServiceResult<DirectoryResponse>.Fail(
                "directories.root-missing",
                "The vault root directory is missing for this account.",
                500);
        }

        DirectoryEntry parent;
        string name;

        if (request.ParentId is { } parentId)
        {
            var found = await db.DirectoryEntries.FirstOrDefaultAsync(
                d => d.Id == parentId && d.OwnerId == ownerId,
                cancellationToken);

            if (found is null)
            {
                return ServiceResult<DirectoryResponse>.Fail(
                    "directories.parent-not-found",
                    "The parent directory was not found.",
                    404);
            }

            parent = found;
            name = request.Name?.Trim() ?? string.Empty;

            try
            {
                VaultPath.ValidateSegment(name);
            }
            catch (ArgumentException exception)
            {
                return ServiceResult<DirectoryResponse>.Fail(
                    "directories.invalid-name",
                    exception.Message,
                    400);
            }
        }
        else
        {
            string candidate;
            if (!string.IsNullOrWhiteSpace(request.Path))
            {
                candidate = request.Path;
            }
            else if (!string.IsNullOrWhiteSpace(request.Name))
            {
                try
                {
                    candidate = VaultPath.Combine(VaultPath.Root, request.Name.Trim());
                }
                catch (ArgumentException exception)
                {
                    return ServiceResult<DirectoryResponse>.Fail(
                        "directories.invalid-name",
                        exception.Message,
                        400);
                }
            }
            else
            {
                return ServiceResult<DirectoryResponse>.Fail(
                    "directories.invalid-path",
                    "Provide either a full path or a parent id with a name.",
                    400);
            }

            string normalized;
            try
            {
                normalized = VaultPath.Normalize(candidate);
            }
            catch (ArgumentException exception)
            {
                return ServiceResult<DirectoryResponse>.Fail(
                    "directories.invalid-path",
                    exception.Message,
                    400);
            }

            if (normalized == VaultPath.Root)
            {
                return ServiceResult<DirectoryResponse>.Fail(
                    "directories.already-exists",
                    "The root directory already exists.",
                    409);
            }

            var (parentPath, segment) = VaultPath.SplitParent(normalized);
            var foundParent = await ResolveAsync(db, ownerId, parentPath, cancellationToken);
            if (foundParent is null)
            {
                return ServiceResult<DirectoryResponse>.Fail(
                    "directories.parent-not-found",
                    $"Parent directory '{parentPath}' was not found.",
                    404);
            }

            parent = foundParent;
            name = segment;
        }

        var directoryExists = await db.DirectoryEntries.AnyAsync(
            d => d.OwnerId == ownerId && d.ParentDirectoryId == parent.Id && d.Name == name,
            cancellationToken);

        var fileExists = await db.Files.AnyAsync(
            f => f.OwnerId == ownerId && f.ParentDirectoryId == parent.Id && f.Name == name,
            cancellationToken);

        if (directoryExists || fileExists)
        {
            return ServiceResult<DirectoryResponse>.Fail(
                "directories.already-exists",
                $"An entry named '{name}' already exists in that directory.",
                409);
        }

        var now = timeProvider.GetUtcNow();
        var entry = new DirectoryEntry
        {
            OwnerId = ownerId,
            ParentDirectoryId = parent.Id,
            Name = name,
            CreatedAt = now,
        };

        db.DirectoryEntries.Add(entry);
        await db.SaveChangesAsync(cancellationToken);

        var paths = await DirectoryPaths.LoadAsync(db, ownerId, cancellationToken);
        return ServiceResult<DirectoryResponse>.Ok(ToResponse(entry, paths));
    }

    public async Task<ServiceResult<DirectoryListingResponse>> ListByPathAsync(
        Guid ownerId,
        string? path,
        CancellationToken cancellationToken)
    {
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);

        string normalized;
        try
        {
            normalized = VaultPath.Normalize(path);
        }
        catch (ArgumentException exception)
        {
            return ServiceResult<DirectoryListingResponse>.Fail(
                "directories.invalid-path",
                exception.Message,
                400);
        }

        var directory = await ResolveAsync(db, ownerId, normalized, cancellationToken);
        if (directory is null)
        {
            return ServiceResult<DirectoryListingResponse>.Fail(
                "directories.not-found",
                $"Directory '{normalized}' was not found.",
                404);
        }

        return await BuildListingAsync(db, ownerId, directory, cancellationToken);
    }

    public async Task<ServiceResult<DirectoryListingResponse>> ListByIdAsync(
        Guid ownerId,
        Guid directoryId,
        CancellationToken cancellationToken)
    {
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);

        var directory = await db.DirectoryEntries.AsNoTracking().FirstOrDefaultAsync(
            d => d.Id == directoryId && d.OwnerId == ownerId,
            cancellationToken);

        if (directory is null)
        {
            return ServiceResult<DirectoryListingResponse>.Fail(
                "directories.not-found",
                "The directory was not found.",
                404);
        }

        return await BuildListingAsync(db, ownerId, directory, cancellationToken);
    }

    public async Task<ServiceResult<DirectoryResponse>> GetByPathAsync(
        Guid ownerId,
        string? path,
        CancellationToken cancellationToken)
    {
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);

        string normalized;
        try
        {
            normalized = VaultPath.Normalize(path);
        }
        catch (ArgumentException exception)
        {
            return ServiceResult<DirectoryResponse>.Fail(
                "directories.invalid-path",
                exception.Message,
                400);
        }

        var directory = await ResolveAsync(db, ownerId, normalized, cancellationToken);
        if (directory is null)
        {
            return ServiceResult<DirectoryResponse>.Fail(
                "directories.not-found",
                $"Directory '{normalized}' was not found.",
                404);
        }

        var paths = await DirectoryPaths.LoadAsync(db, ownerId, cancellationToken);
        return ServiceResult<DirectoryResponse>.Ok(ToResponse(directory, paths));
    }

    public static async Task<DirectoryEntry?> ResolveAsync(
        CoordinatorDbContext db,
        Guid ownerId,
        string path,
        CancellationToken cancellationToken)
    {
        var normalized = VaultPath.Normalize(path);
        var segments = VaultPath.Segments(normalized);

        var current = await db.DirectoryEntries.FirstOrDefaultAsync(
            d => d.OwnerId == ownerId && d.ParentDirectoryId == null,
            cancellationToken);

        foreach (var segment in segments)
        {
            if (current is null)
            {
                return null;
            }

            current = await db.DirectoryEntries.FirstOrDefaultAsync(
                d => d.OwnerId == ownerId && d.ParentDirectoryId == current.Id && d.Name == segment,
                cancellationToken);
        }

        return current;
    }

    private static async Task<DirectoryEntry?> GetRootAsync(
        CoordinatorDbContext db,
        Guid ownerId,
        CancellationToken cancellationToken) =>
        await db.DirectoryEntries.FirstOrDefaultAsync(
            d => d.OwnerId == ownerId && d.ParentDirectoryId == null,
            cancellationToken);

    private static async Task<ServiceResult<DirectoryListingResponse>> BuildListingAsync(
        CoordinatorDbContext db,
        Guid ownerId,
        DirectoryEntry directory,
        CancellationToken cancellationToken)
    {
        var paths = await DirectoryPaths.LoadAsync(db, ownerId, cancellationToken);

        var childDirectories = await db.DirectoryEntries
            .Where(d => d.OwnerId == ownerId && d.ParentDirectoryId == directory.Id)
            .AsNoTracking()
            .ToListAsync(cancellationToken);

        var files = await db.Files
            .Where(f => f.OwnerId == ownerId && f.ParentDirectoryId == directory.Id)
            .AsNoTracking()
            .ToListAsync(cancellationToken);

        var children = new List<DirectoryChildResponse>(childDirectories.Count + files.Count);
        children.AddRange(childDirectories
            .OrderBy(d => d.Name, StringComparer.OrdinalIgnoreCase)
            .Select(d => new DirectoryChildResponse(
                d.Id,
                d.Name,
                "directory",
                null,
                null,
                d.CreatedAt)));

        children.AddRange(files
            .OrderBy(f => f.Name, StringComparer.OrdinalIgnoreCase)
            .Select(f => new DirectoryChildResponse(
                f.Id,
                f.Name,
                "file",
                f.Size,
                f.Status,
                f.CreatedAt)));

        return ServiceResult<DirectoryListingResponse>.Ok(
            new DirectoryListingResponse(ToResponse(directory, paths), children));
    }

    private static DirectoryResponse ToResponse(DirectoryEntry directory, DirectoryPaths paths) =>
        new(
            directory.Id,
            directory.ParentDirectoryId,
            directory.Name,
            paths.ForDirectory(directory.Id),
            directory.CreatedAt);
}