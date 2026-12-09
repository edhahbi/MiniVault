using System.Net;

using MiniVault.Protocol.Checksums;
using MiniVault.Protocol.Contracts;
using MiniVault.TestSupport;

namespace MiniVault.IntegrationTests;

public sealed class CoreWorkflowTests(MiniVaultClusterFixture fixture)
    : IClassFixture<MiniVaultClusterFixture>
{
    [Fact]
    public async Task UploadSingleBlockFile_DownloadsIdenticalContent()
    {
        using var api = await fixture.CreateUserAsync("single");
        var content = TestData.Create(1024);

        var file = await MiniVaultClusterFixture.UploadAsync(api, content, "/single.bin");

        Assert.Equal(FileStatus.Available, file.Status);
        Assert.Equal(Sha256Checksum.Compute(content), file.ContentHash);
        var block = Assert.Single(file.Blocks!);
        Assert.Equal(2, block.Replicas.Count);
        Assert.All(block.Replicas, replica => Assert.Equal(ReplicaState.Healthy, replica.State));

        var downloaded = await MiniVaultClusterFixture.DownloadAsync(api, "/single.bin");
        Assert.Equal(content, downloaded);
    }

    [Fact]
    public async Task UploadMultiBlockFile_DownloadsIdenticalContent()
    {
        using var api = await fixture.CreateUserAsync("multi");
        var content = TestData.Create(200_000);

        var file = await MiniVaultClusterFixture.UploadAsync(api, content, "/multi.bin");

        Assert.Equal(FileStatus.Available, file.Status);
        Assert.Equal(4, file.Blocks!.Count);
        Assert.All(
            file.Blocks,
            block =>
            {
                Assert.Equal(2, block.Replicas.Count);
                Assert.Equal(
                    2,
                    block.Replicas.Select(replica => replica.NodeId).Distinct().Count());
            });

        var downloaded = await MiniVaultClusterFixture.DownloadAsync(api, "/multi.bin");
        Assert.Equal(content, downloaded);
    }

    [Fact]
    public async Task UploadEmptyFile_DownloadsEmptyContent()
    {
        using var api = await fixture.CreateUserAsync("empty");

        var file = await MiniVaultClusterFixture.UploadAsync(api, [], "/empty.bin");

        Assert.Equal(FileStatus.Available, file.Status);
        Assert.Empty(file.Blocks!);
        Assert.Equal(Sha256Checksum.Compute([]), file.ContentHash);

        var downloaded = await MiniVaultClusterFixture.DownloadAsync(api, "/empty.bin");
        Assert.Empty(downloaded);
    }

    [Fact]
    public async Task OtherUserCannotReadOrDeleteFile()
    {
        using var alice = await fixture.CreateUserAsync("alice");
        using var bob = await fixture.CreateUserAsync("bob");
        var file = await MiniVaultClusterFixture.UploadAsync(alice, TestData.Create(2048), "/private.bin");

        var read = await Assert.ThrowsAsync<VaultApiException>(
            () => bob.GetFileByPathAsync("/private.bin", CancellationToken.None));
        Assert.Equal(HttpStatusCode.NotFound, read.StatusCode);

        var delete = await Assert.ThrowsAsync<VaultApiException>(
            () => bob.DeleteFileAsync(file.Id, CancellationToken.None));
        Assert.Equal(HttpStatusCode.NotFound, delete.StatusCode);

        Assert.Equal(
            await MiniVaultClusterFixture.DownloadAsync(alice, "/private.bin"),
            TestData.Create(2048));
    }

    [Fact]
    public async Task DeleteFile_RemovesReplicasFromEveryNode()
    {
        using var api = await fixture.CreateUserAsync("delete");
        var file = await MiniVaultClusterFixture.UploadAsync(api, TestData.Create(100_000), "/delete.bin");
        var blockIds = file.Blocks!.Select(block => block.Id).ToArray();

        await api.DeleteFileAsync(file.Id, CancellationToken.None);

        await TestWait.UntilAsync(
            _ => Task.FromResult(
                fixture.Nodes.All(
                    node => blockIds.All(blockId => !node.Store.Contains(blockId)))),
            deleted => deleted,
            TimeSpan.FromSeconds(10),
            "all replicas to be deleted");

        var read = await Assert.ThrowsAsync<VaultApiException>(
            () => api.GetFileByPathAsync("/delete.bin", CancellationToken.None));
        Assert.Equal(HttpStatusCode.NotFound, read.StatusCode);
    }

    [Fact]
    public async Task RestartNode_RecoversPersistedBlocks()
    {
        using var api = await fixture.CreateUserAsync("restart");
        var content = TestData.Create(MiniVaultClusterFixture.BlockSizeBytes + 100);
        var file = await MiniVaultClusterFixture.UploadAsync(api, content, "/restart.bin");
        var blockIds = file.Blocks!.Select(block => block.Id).ToHashSet();

        var node = fixture.Nodes.First(
            candidate => blockIds.Any(blockId => candidate.Store.Contains(blockId)));
        var storedBlocks = node.Store.BlockIds.Where(blockIds.Contains).ToArray();
        Assert.NotEmpty(storedBlocks);

        var nodeId = node.NodeId;
        var dataDirectory = node.DataDirectory;
        await fixture.StopNodeAsync(node);

        var restarted = await fixture.StartNodeAsync(nodeId, dataDirectory);
        Assert.All(storedBlocks, blockId => Assert.True(restarted.Store.Contains(blockId)));

        await fixture.WaitForHealthyNodesAsync(3, TimeSpan.FromSeconds(20));

        var downloaded = await MiniVaultClusterFixture.DownloadAsync(api, "/restart.bin");
        Assert.Equal(content, downloaded);
    }

    [Fact]
    public async Task DashboardLogin_RendersAdminOverview()
    {
        using var anonymousHandler = new HttpClientHandler
        {
            AllowAutoRedirect = false,
        };
        using var anonymous = new HttpClient(anonymousHandler)
        {
            BaseAddress = new Uri(fixture.CoordinatorUrl),
        };

        using var unauthorized = await anonymous.GetAsync("/admin");
        Assert.Equal(HttpStatusCode.Redirect, unauthorized.StatusCode);
        Assert.StartsWith(
            "/login",
            new Uri(new Uri(fixture.CoordinatorUrl), unauthorized.Headers.Location!).PathAndQuery);

        using var handler = new HttpClientHandler
        {
            UseCookies = true,
            CookieContainer = new CookieContainer(),
            AllowAutoRedirect = false,
        };
        using var browser = new HttpClient(handler)
        {
            BaseAddress = new Uri(fixture.CoordinatorUrl),
        };

        using var form = new FormUrlEncodedContent(
            new Dictionary<string, string>
            {
                ["username"] = "admin",
                ["password"] = MiniVaultClusterFixture.AdminPassword,
                ["returnUrl"] = "/admin",
            });

        using var login = await browser.PostAsync("/auth/login", form);
        Assert.Equal(HttpStatusCode.Redirect, login.StatusCode);
        Assert.Equal("/admin", login.Headers.Location!.OriginalString);

        using var page = await browser.GetAsync("/admin");
        Assert.Equal(HttpStatusCode.OK, page.StatusCode);
        Assert.Contains("Cluster overview", await page.Content.ReadAsStringAsync());

        using var nodes = await browser.GetAsync("/nodes");
        Assert.Equal(HttpStatusCode.OK, nodes.StatusCode);
        var nodesHtml = await nodes.Content.ReadAsStringAsync();
        Assert.Contains("Storage nodes", nodesHtml);
        Assert.Contains("nodesCapacityChart", nodesHtml);

        using var replication = await browser.GetAsync("/replication");
        Assert.Equal(HttpStatusCode.OK, replication.StatusCode);
        var replicationHtml = await replication.Content.ReadAsStringAsync();
        Assert.Contains("Under-replicated blocks", replicationHtml);
        Assert.Contains("replicaHealthChart", replicationHtml);
    }

    [Fact]
    public async Task RegularUserCannotOpenAdminConsole()
    {
        var username = $"user_{Guid.NewGuid():N}"[..24];
        using var anonymous = new VaultApiClient(fixture.CoordinatorUrl, accessToken: null);
        await anonymous.RegisterAsync(username, "test-password-123", CancellationToken.None);

        using var handler = new HttpClientHandler
        {
            UseCookies = true,
            CookieContainer = new CookieContainer(),
            AllowAutoRedirect = false,
        };
        using var browser = new HttpClient(handler)
        {
            BaseAddress = new Uri(fixture.CoordinatorUrl),
        };

        using var form = new FormUrlEncodedContent(
            new Dictionary<string, string>
            {
                ["username"] = username,
                ["password"] = "test-password-123",
                ["returnUrl"] = "/admin",
            });

        using var login = await browser.PostAsync("/auth/login", form);
        Assert.Equal(HttpStatusCode.Redirect, login.StatusCode);

        using var page = await browser.GetAsync("/admin");
        Assert.Equal(HttpStatusCode.Redirect, page.StatusCode);
        Assert.StartsWith(
            "/access-denied",
            new Uri(new Uri(fixture.CoordinatorUrl), page.Headers.Location!).PathAndQuery);
    }
}