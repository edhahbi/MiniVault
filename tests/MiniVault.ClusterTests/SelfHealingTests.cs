using MiniVault.Protocol.Contracts;
using MiniVault.TestSupport;

namespace MiniVault.ClusterTests;

public sealed class SelfHealingTests(MiniVaultClusterFixture fixture)
    : IClassFixture<MiniVaultClusterFixture>
{
    [Fact]
    public async Task StoppingNode_TriggersRepair_AndDownloadStillSucceeds()
    {
        using var api = await fixture.CreateUserAsync("heal");
        var content = TestData.Create(200_000);
        var file = await MiniVaultClusterFixture.UploadAsync(api, content, "/heal.bin");

        var blocks = file.Blocks!;
        Assert.Equal(4, blocks.Count);
        Assert.Equal(
            blocks.Count * 2,
            blocks.Sum(block => block.Replicas.Count(replica => replica.State == ReplicaState.Healthy)));

        using var admin = new VaultApiClient(
            fixture.CoordinatorUrl,
            await fixture.GetAdminTokenAsync());

        var victimId = blocks[0].Replicas[0].NodeId;
        var victim = fixture.Nodes.Single(node => node.NodeId == victimId);
        var victimBlockIds = blocks
            .Where(block => block.Replicas.Any(replica => replica.NodeId == victimId))
            .Select(block => block.Id)
            .ToArray();
        Assert.NotEmpty(victimBlockIds);

        await fixture.StopNodeAsync(victim);

        var metrics = await TestWait.UntilAsync(
            cancellationToken => admin.GetMetricsAsync(cancellationToken),
            value => value.NodesOffline == 1
                && value.UnderReplicatedBlocks == 0
                && value.RepairsCompleted >= 1
                && value.HealthyReplicas == blocks.Count * 2,
            TimeSpan.FromSeconds(30),
            "failure detection and automatic repair");

        Assert.True(metrics.RepairsCompleted >= 1);
        Assert.Equal(0, metrics.LostBlocks);
        Assert.All(
            metrics.RecentRepairs,
            repair => Assert.Equal(RepairStatus.Completed, repair.Status));

        var downloaded = await MiniVaultClusterFixture.DownloadAsync(api, "/heal.bin");
        Assert.Equal(content, downloaded);
    }
}
