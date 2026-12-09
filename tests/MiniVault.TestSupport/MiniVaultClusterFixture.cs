using System.Globalization;

using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

using MiniVault.Coordinator;
using MiniVault.Protocol.Contracts;
using MiniVault.StorageNode;
using MiniVault.StorageNode.Blocks;
using MiniVault.StorageNode.Tcp;

namespace MiniVault.TestSupport;

public sealed class NodeHandle(
    Guid nodeId,
    string dataDirectory,
    int tcpPort,
    IHost host,
    BlockStore store)
{
    public Guid NodeId { get; } = nodeId;

    public string DataDirectory { get; } = dataDirectory;

    public int TcpPort { get; } = tcpPort;

    public IHost Host { get; } = host;

    public BlockStore Store { get; } = store;
}

/// <summary>Runs one Coordinator and three Storage Nodes in-process on ephemeral ports.</summary>
public sealed class MiniVaultClusterFixture : IAsyncLifetime
{
    public const string SharedSecret = "integration-test-cluster-secret";
    public const string AdminPassword = "integration-admin-password";
    public const string HealthToken = "integration-test-health-token";
    public const int BlockSizeBytes = 64 * 1024;

    private readonly List<NodeHandle> nodes = [];
    private Dictionary<string, string?> coordinatorSettings = [];
    private string coordinatorContentRoot = string.Empty;
    private string? adminToken;

    /// <summary>The fixture's own PostgreSQL database on the shared test server.</summary>
    public string ConnectionString { get; private set; } = string.Empty;

    public string RootDirectory { get; private set; } = string.Empty;

    public string CoordinatorUrl { get; private set; } = string.Empty;

    public WebApplication Coordinator { get; private set; } = null!;

    public IReadOnlyList<NodeHandle> Nodes => nodes;

    public async ValueTask InitializeAsync()
    {
        RootDirectory = Path.Combine(
            Path.GetTempPath(),
            "minivault-tests",
            Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(RootDirectory);

        ConnectionString = await PostgresTestServer.CreateDatabaseAsync();
        coordinatorSettings = new Dictionary<string, string?>
        {
            ["ConnectionStrings:Default"] = ConnectionString,
            ["Cluster:SharedSecret"] = SharedSecret,
            ["Cluster:ReplicationFactor"] = "2",
            ["Cluster:BlockSizeBytes"] = BlockSizeBytes.ToString(CultureInfo.InvariantCulture),
            ["Cluster:HeartbeatIntervalSeconds"] = "1",
            ["Cluster:SuspectAfterSeconds"] = "2",
            ["Cluster:OfflineAfterSeconds"] = "4",
            ["Cluster:NodeMonitorIntervalSeconds"] = "1",
            ["Cluster:RepairScanIntervalSeconds"] = "1",
            ["Cluster:RepairRetryDelaySeconds"] = "2",
            ["Cluster:CleanupIntervalSeconds"] = "5",
            ["Cluster:StaleUploadMinutes"] = "5",
            ["Cluster:MaxRepairOperationsPerScan"] = "10",
            ["Cluster:MaxFileSizeBytes"] = (64L * 1024 * 1024).ToString(CultureInfo.InvariantCulture),
            ["Jwt:Issuer"] = "MiniVault.Tests",
            ["Jwt:Audience"] = "MiniVault.Tests",
            ["Jwt:SigningKey"] = "integration-test-signing-key-0123456789abcdef",
            ["Jwt:AccessTokenMinutes"] = "60",
            ["Admin:Username"] = "admin",
            ["Admin:Password"] = AdminPassword,
            ["Monitoring:HealthToken"] = HealthToken,
            ["RateLimiting:AuthPermitLimit"] = "1000",
        };

        coordinatorContentRoot = Path.GetFullPath(
            Path.Combine(
                AppContext.BaseDirectory,
                "..",
                "..",
                "..",
                "..",
                "..",
                "src",
                "MiniVault.Coordinator"));

        Coordinator = await StartCoordinatorAsync("http://127.0.0.1:0");
        CoordinatorUrl = Coordinator.Urls.First();

        for (var index = 0; index < 3; index++)
        {
            await StartNodeAsync(
                Guid.NewGuid(),
                Path.Combine(RootDirectory, $"node-{index}"));
        }

        await WaitForHealthyNodesAsync(3, TimeSpan.FromSeconds(20));
    }

    public async ValueTask DisposeAsync()
    {
        if (Coordinator is null)
        {
            return;
        }

        foreach (var node in nodes.ToArray())
        {
            await StopNodeAsync(node);
        }

        await Coordinator.StopAsync();
        await Coordinator.DisposeAsync();

        try
        {
            if (Directory.Exists(RootDirectory))
            {
                Directory.Delete(RootDirectory, recursive: true);
            }
        }
        catch (IOException)
        {
            // A node may still hold a file handle; the temp directory is disposable.
        }
    }

    /// <summary>
    /// Stops the Coordinator and starts a new one on the same URL and database, as after a
    /// process restart. Nodes keep running and reconnect on their next heartbeat.
    /// </summary>
    public async Task RestartCoordinatorAsync()
    {
        await Coordinator.StopAsync();
        await Coordinator.DisposeAsync();
        adminToken = null;
        Coordinator = await StartCoordinatorAsync(CoordinatorUrl);
    }

    private async Task<WebApplication> StartCoordinatorAsync(string url)
    {
        var app = await CoordinatorApp.BuildAsync(
            [],
            builder =>
            {
                builder.Configuration.AddInMemoryCollection(coordinatorSettings);
                builder.Logging.ClearProviders();
            },
            contentRoot: coordinatorContentRoot,
            url: url);

        await app.StartAsync();
        return app;
    }

    public async Task<NodeHandle> StartNodeAsync(
        Guid nodeId,
        string dataDirectory,
        IReadOnlyDictionary<string, string?>? settingOverrides = null)
    {
        var host = StorageNodeApp.BuildHost(
            [],
            builder =>
            {
                builder.Configuration.AddInMemoryCollection(
                    new Dictionary<string, string?>
                    {
                        ["Node:NodeId"] = nodeId.ToString("D"),
                        ["Node:AdvertisedHost"] = "127.0.0.1",
                        ["Node:TcpPort"] = "0",
                        ["Node:DataDirectory"] = dataDirectory,
                        ["Node:CoordinatorUrl"] = CoordinatorUrl,
                        ["Node:ClusterSecret"] = SharedSecret,
                        ["Node:HeartbeatIntervalSeconds"] = "1",
                        ["Node:CapacityBytes"] = (64L * 1024 * 1024).ToString(CultureInfo.InvariantCulture),
                        ["Node:MaxBlockSizeBytes"] = (4 * 1024 * 1024).ToString(CultureInfo.InvariantCulture),
                    });
                if (settingOverrides is not null)
                {
                    builder.Configuration.AddInMemoryCollection(settingOverrides);
                }

                builder.Logging.ClearProviders();
            });

        await host.StartAsync();
        var tcp = host.Services.GetRequiredService<TcpBlockServer>();
        await tcp.WaitUntilStartedAsync(CancellationToken.None);
        var store = host.Services.GetRequiredService<BlockStore>();
        var handle = new NodeHandle(nodeId, dataDirectory, tcp.ListeningPort, host, store);
        nodes.Add(handle);
        return handle;
    }

    public async Task StopNodeAsync(NodeHandle node)
    {
        nodes.Remove(node);
        await node.Host.StopAsync();
        node.Host.Dispose();
    }

    public async Task<VaultApiClient> CreateUserAsync(string prefix)
    {
        var username = $"{prefix}_{Guid.NewGuid():N}"[..24];
        using var anonymous = new VaultApiClient(CoordinatorUrl, accessToken: null);
        var auth = await anonymous.RegisterAsync(
            username,
            "test-password-123",
            CancellationToken.None);

        return new VaultApiClient(CoordinatorUrl, auth.AccessToken);
    }

    public async Task<string> GetAdminTokenAsync()
    {
        if (adminToken is not null)
        {
            return adminToken;
        }

        using var anonymous = new VaultApiClient(CoordinatorUrl, accessToken: null);
        var auth = await anonymous.LoginAsync("admin", AdminPassword, CancellationToken.None);
        adminToken = auth.AccessToken;
        return adminToken;
    }

    public static Task<FileResponse> UploadAsync(
        VaultApiClient api,
        byte[] content,
        string path,
        CancellationToken cancellationToken = default) =>
        api.UploadAsync(path, content, cancellationToken);

    public static Task<byte[]> DownloadAsync(
        VaultApiClient api,
        string path,
        CancellationToken cancellationToken = default) =>
        api.DownloadByPathAsync(path, cancellationToken);

    public async Task WaitForHealthyNodesAsync(int expected, TimeSpan timeout)
    {
        using var admin = new VaultApiClient(CoordinatorUrl, await GetAdminTokenAsync());
        await TestWait.UntilAsync(
            cancellationToken => admin.GetClusterStatusAsync(cancellationToken),
            status => status.NodesHealthy >= expected,
            timeout,
            $"{expected} healthy storage nodes");
    }
}

public static class TestWait
{
    public static async Task<T> UntilAsync<T>(
        Func<CancellationToken, Task<T>> probe,
        Func<T, bool> predicate,
        TimeSpan timeout,
        string description,
        CancellationToken cancellationToken = default)
    {
        var deadline = DateTime.UtcNow + timeout;
        T? last = default;

        while (DateTime.UtcNow < deadline)
        {
            last = await probe(cancellationToken);
            if (predicate(last))
            {
                return last;
            }

            await Task.Delay(100, cancellationToken);
        }

        throw new TimeoutException(
            $"Timed out after {timeout.TotalSeconds:0}s waiting for {description}. Last value: {last}");
    }
}

public static class TestData
{
    public static byte[] Create(int length)
    {
        var data = new byte[length];
        for (var index = 0; index < data.Length; index++)
        {
            data[index] = (byte)((index * 31 + 7) % 251);
        }

        return data;
    }
}