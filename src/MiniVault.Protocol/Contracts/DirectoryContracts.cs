namespace MiniVault.Protocol.Contracts;

public sealed record CreateDirectoryRequest(string? Path, Guid? ParentId, string? Name);

public sealed record DirectoryResponse(
    Guid Id,
    Guid? ParentId,
    string Name,
    string Path,
    DateTimeOffset CreatedAt);

public sealed record DirectoryChildResponse(
    Guid Id,
    string Name,
    string Type,
    long? Size,
    FileStatus? Status,
    DateTimeOffset CreatedAt);

public sealed record DirectoryListingResponse(
    DirectoryResponse Directory,
    IReadOnlyList<DirectoryChildResponse> Children);
