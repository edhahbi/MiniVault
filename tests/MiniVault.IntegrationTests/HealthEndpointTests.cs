using System.Net;
using System.Text.Json;

using MiniVault.TestSupport;

namespace MiniVault.IntegrationTests;

public sealed class HealthEndpointTests(MiniVaultClusterFixture fixture)
    : IClassFixture<MiniVaultClusterFixture>
{
    [Fact]
    public async Task HealthLive_IsAnonymousAndReportsOk()
    {
        using var client = CreateClient();

        using var response = await client.GetAsync("/health/live");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.Equal("ok", body.RootElement.GetProperty("status").GetString());
    }

    [Fact]
    public async Task HealthReady_RequiresMonitoringToken()
    {
        using var client = CreateClient();

        using var anonymous = await client.GetAsync("/health/ready");
        Assert.Equal(HttpStatusCode.Unauthorized, anonymous.StatusCode);

        using var authenticated = await ReadReadyAsync(client);
        Assert.Equal("ok", authenticated.RootElement.GetProperty("status").GetString());
    }

    [Fact]
    public async Task HealthReady_ReportsAggregateStateWithoutOperationalDetails()
    {
        using var client = CreateClient();

        using var health = await ReadReadyAsync(client);
        var root = health.RootElement;

        Assert.Equal("ok", root.GetProperty("status").GetString());
        Assert.Equal(3, root.GetProperty("healthyNodes").GetInt32());
        Assert.Equal(0, root.GetProperty("suspectNodes").GetInt32());
        Assert.Equal(0, root.GetProperty("offlineNodes").GetInt32());
        Assert.Equal(0, root.GetProperty("underReplicatedBlocks").GetInt32());
        Assert.Equal(0, root.GetProperty("lostBlocks").GetInt32());
        Assert.Equal(0, root.GetProperty("activeRepairs").GetInt32());
        Assert.False(root.TryGetProperty("files", out _));
        Assert.False(root.TryGetProperty("nodes", out _));
        Assert.DoesNotContain("/app", root.GetRawText(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task HealthReady_ReflectsStoppedStorageNode()
    {
        using var client = CreateClient();
        var node = fixture.Nodes[0];

        await fixture.StopNodeAsync(node);

        var healthy = await TestWait.UntilAsync(
            _ => HealthyNodesAsync(client),
            count => count == 2,
            TimeSpan.FromSeconds(20),
            "health endpoint to report two healthy nodes");
        Assert.Equal(2, healthy);

        using var health = await ReadReadyAsync(client);
        Assert.Equal(
            1,
            health.RootElement.GetProperty("suspectNodes").GetInt32()
            + health.RootElement.GetProperty("offlineNodes").GetInt32());

        await fixture.StartNodeAsync(node.NodeId, node.DataDirectory);
        await fixture.WaitForHealthyNodesAsync(3, TimeSpan.FromSeconds(20));
    }

    private HttpClient CreateClient() => new() { BaseAddress = new Uri(fixture.CoordinatorUrl) };

    private static async Task<JsonDocument> ReadReadyAsync(HttpClient client)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, "/health/ready");
        request.Headers.Add("X-MiniVault-Monitoring-Token", MiniVaultClusterFixture.HealthToken);

        using var response = await client.SendAsync(request);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return JsonDocument.Parse(await response.Content.ReadAsStringAsync());
    }

    private static async Task<int> HealthyNodesAsync(HttpClient client)
    {
        using var health = await ReadReadyAsync(client);
        return health.RootElement.GetProperty("healthyNodes").GetInt32();
    }
}