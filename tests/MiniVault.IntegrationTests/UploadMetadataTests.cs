using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

using MiniVault.Coordinator.Application.Common;
using MiniVault.Coordinator.Application.Files;
using MiniVault.Protocol.Contracts;
using MiniVault.TestSupport;

namespace MiniVault.IntegrationTests;

/// <summary>
/// Milestone 04: idempotency keys on upload initiation (G-04, service level; the HTTP header is M5)
/// and upload races settled by the metadata store.
/// </summary>
public sealed class UploadMetadataTests(MiniVaultClusterFixture fixture)
    : IClassFixture<MiniVaultClusterFixture>
{
    private const string ContentHash = "0000000000000000000000000000000000000000000000000000000000000000";

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Initiate_SameKeyAndRequest_ReturnsTheOriginalPlan()
    {
        var ownerId = await CreateOwnerAsync();
        var request = Request("/same.bin");

        var first = await InitiateAsync(ownerId, request, "key-same");
        var second = await InitiateAsync(ownerId, request, "key-same");

        Assert.True(first.IsSuccess && second.IsSuccess);
        Assert.Equal(first.Value!.FileId, second.Value!.FileId);
        Assert.Equal(first.Value.UploadId, second.Value.UploadId);
        Assert.Equal(first.Value.BlockSizeBytes, second.Value.BlockSizeBytes);
        Assert.Equal(
            first.Value.Blocks.Select(b => (b.BlockId, b.Index, b.Size, Nodes: string.Join(',', b.Destinations.Select(d => d.NodeId).Order()))),
            second.Value.Blocks.Select(b => (b.BlockId, b.Index, b.Size, Nodes: string.Join(',', b.Destinations.Select(d => d.NodeId).Order()))));
        Assert.Equal(1, await CountUploadsAsync(ownerId));
    }

    [Fact]
    public async Task Initiate_SameKeyDifferentRequest_Conflicts()
    {
        var ownerId = await CreateOwnerAsync();
        await InitiateAsync(ownerId, Request("/a.bin"), "key-reused");

        var differentPath = await InitiateAsync(ownerId, Request("/b.bin"), "key-reused");
        var differentSize = await InitiateAsync(ownerId, Request("/a.bin", size: 10), "key-reused");

        Assert.All([differentPath, differentSize], result =>
        {
            Assert.Equal("idempotency.conflict", result.Error?.Code);
            Assert.Equal(409, result.Error!.StatusCode);
        });
        Assert.Equal(1, await CountUploadsAsync(ownerId));
    }

    [Fact]
    public async Task Initiate_SameKeyConcurrently_CreatesOneUpload()
    {
        var ownerId = await CreateOwnerAsync();
        var request = Request("/race.bin");

        var results = await Task.WhenAll(Enumerable.Range(0, 8).Select(_ => InitiateAsync(ownerId, request, "key-race")));

        Assert.All(results, result => Assert.True(result.IsSuccess, result.Error?.Code));
        Assert.Single(results.Select(result => result.Value!.UploadId).Distinct());
        Assert.Equal(1, await CountUploadsAsync(ownerId));
    }

    [Fact]
    public async Task Initiate_SameKeyForDifferentOwners_CreatesSeparateUploads()
    {
        var first = await InitiateAsync(await CreateOwnerAsync(), Request("/shared.bin"), "key-shared");
        var second = await InitiateAsync(await CreateOwnerAsync(), Request("/shared.bin"), "key-shared");

        Assert.True(first.IsSuccess && second.IsSuccess);
        Assert.NotEqual(first.Value!.UploadId, second.Value!.UploadId);
    }

    [Theory]
    [InlineData("")]
    [InlineData("has space")]
    [InlineData("é")]
    public async Task Initiate_InvalidKey_IsRejected(string key)
    {
        var ownerId = await CreateOwnerAsync();

        var result = await InitiateAsync(ownerId, Request("/invalid.bin"), key);

        Assert.Equal("idempotency.invalid-key", result.Error?.Code);
        Assert.Equal(0, await CountUploadsAsync(ownerId));
    }

    [Fact]
    public async Task Initiate_KeyLongerThan128Characters_IsRejected()
    {
        var ownerId = await CreateOwnerAsync();

        var result = await InitiateAsync(ownerId, Request("/long.bin"), new string('k', 129));

        Assert.Equal("idempotency.invalid-key", result.Error?.Code);
    }

    [Fact]
    public async Task Initiate_SameNameConcurrentlyWithoutKey_OneWinsAndTheRestConflict()
    {
        // The unique index decides the race; losers get the same 409 as a sequential duplicate.
        var ownerId = await CreateOwnerAsync();

        var results = await Task.WhenAll(Enumerable.Range(0, 8).Select(_ => InitiateAsync(ownerId, Request("/contended.bin"), null)));

        Assert.Single(results, result => result.IsSuccess);
        Assert.All(results.Where(result => !result.IsSuccess), result => Assert.Equal("uploads.already-exists", result.Error?.Code));
        Assert.Equal(1, await CountUploadsAsync(ownerId));
    }

    [Fact]
    public async Task Complete_FileAlreadyDeleting_ReturnsFileNotUploadingInsteadOfFailing()
    {
        var ownerId = await CreateOwnerAsync();
        var plan = (await InitiateAsync(ownerId, Request("/deleted-meanwhile.bin"), null)).Value!;
        await using (var db = await PostgresTestServer.CreateFactory(fixture.ConnectionString).CreateDbContextAsync(Token))
        {
            await db.Files.Where(f => f.Id == plan.FileId)
                .ExecuteUpdateAsync(setters => setters.SetProperty(f => f.Status, FileStatus.Deleting), Token);
        }

        await using var scope = fixture.Coordinator.Services.CreateAsyncScope();
        var result = await scope.ServiceProvider.GetRequiredService<UploadService>()
            .CompleteAsync(ownerId, plan.UploadId, new UploadCompleteRequest([]), Token);

        Assert.Equal("uploads.file-not-uploading", result.Error?.Code);
        Assert.Equal(409, result.Error!.StatusCode);
    }

    private static UploadInitiateRequest Request(string path, long size = MiniVaultClusterFixture.BlockSizeBytes * 2) =>
        new(path, size, ContentHash);

    private async Task<ServiceResult<UploadPlanResponse>> InitiateAsync(Guid ownerId, UploadInitiateRequest request, string? key)
    {
        await using var scope = fixture.Coordinator.Services.CreateAsyncScope();
        var uploads = scope.ServiceProvider.GetRequiredService<UploadService>();
        return await uploads.InitiateAsync(ownerId, request, key, Token);
    }

    private async Task<Guid> CreateOwnerAsync()
    {
        using var api = await fixture.CreateUserAsync("idem");
        return (await api.GetCurrentUserAsync(Token)).Id;
    }

    private async Task<int> CountUploadsAsync(Guid ownerId)
    {
        await using var db = await PostgresTestServer.CreateFactory(fixture.ConnectionString).CreateDbContextAsync(Token);
        return await db.UploadOperations.CountAsync(u => u.OwnerId == ownerId, Token);
    }
}