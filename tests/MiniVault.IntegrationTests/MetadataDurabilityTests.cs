using System.Net;

using MiniVault.TestSupport;

using Npgsql;

namespace MiniVault.IntegrationTests;

/// <summary>Milestone 04: metadata outlives the Coordinator process, and a database outage fails closed.</summary>
public sealed class MetadataDurabilityTests(MiniVaultClusterFixture fixture)
    : IClassFixture<MiniVaultClusterFixture>
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task RestartCoordinator_KeepsUsersDirectoriesAndFiles()
    {
        var (api, credentials) = await RegisterAsync("restart");
        using var _ = api;
        await api.CreateDirectoryAsync("/docs", Token);
        var content = TestData.Create((MiniVaultClusterFixture.BlockSizeBytes * 2) + 7);
        var uploaded = await MiniVaultClusterFixture.UploadAsync(api, content, "/docs/report.bin", Token);

        await fixture.RestartCoordinatorAsync();
        await fixture.WaitForHealthyNodesAsync(3, TimeSpan.FromSeconds(20));

        using var anonymous = new VaultApiClient(fixture.CoordinatorUrl, accessToken: null);
        var login = await anonymous.LoginAsync(credentials.Username, credentials.Password, Token);
        using var relogged = new VaultApiClient(fixture.CoordinatorUrl, login.AccessToken);
        var file = await relogged.GetFileByPathAsync("/docs/report.bin", Token);
        Assert.Equal(uploaded.Id, file.Id);
        Assert.Equal(uploaded.ContentHash, file.ContentHash);
        Assert.Equal(content, await MiniVaultClusterFixture.DownloadAsync(relogged, "/docs/report.bin", Token));
    }

    [Fact]
    public async Task MetadataDatabaseUnavailable_ApiFailsClosedThenRecovers()
    {
        var (api, _) = await RegisterAsync("outage");
        using var __ = api;
        var before = TestData.Create(MiniVaultClusterFixture.BlockSizeBytes + 3);
        await MiniVaultClusterFixture.UploadAsync(api, before, "/before.bin", Token);

        await SetDatabaseAvailableAsync(available: false);
        VaultApiException failure;
        HttpStatusCode live;
        try
        {
            failure = await Assert.ThrowsAsync<VaultApiException>(
                () => MiniVaultClusterFixture.UploadAsync(api, TestData.Create(100), "/during.bin", Token));
            using var http = new HttpClient { BaseAddress = new Uri(fixture.CoordinatorUrl) };
            using var liveness = await http.GetAsync("/health/live", Token);
            live = liveness.StatusCode;
        }
        finally
        {
            await SetDatabaseAvailableAsync(available: true);
        }

        Assert.Equal(HttpStatusCode.InternalServerError, failure.StatusCode);
        Assert.Equal(HttpStatusCode.OK, live);

        // Pooled connections were killed; the first calls after recovery may still fail.
        var after = TestData.Create(MiniVaultClusterFixture.BlockSizeBytes + 5);
        await TestWait.UntilAsync(
            async cancellationToken =>
            {
                try
                {
                    return await MiniVaultClusterFixture.UploadAsync(api, after, $"/after-{Guid.NewGuid():N}.bin", cancellationToken);
                }
                catch (VaultApiException)
                {
                    return null;
                }
            },
            file => file is not null,
            TimeSpan.FromSeconds(20),
            "an upload after the database came back");
        Assert.Equal(before, await MiniVaultClusterFixture.DownloadAsync(api, "/before.bin", Token));
        var failed = await Assert.ThrowsAsync<VaultApiException>(() => api.GetFileByPathAsync("/during.bin", Token));
        Assert.Equal(HttpStatusCode.NotFound, failed.StatusCode);
        await fixture.WaitForHealthyNodesAsync(3, TimeSpan.FromSeconds(20));
    }

    private sealed record Credentials(string Username, string Password);

    private async Task<(VaultApiClient Api, Credentials Credentials)> RegisterAsync(string prefix)
    {
        var credentials = new Credentials($"{prefix}_{Guid.NewGuid():N}"[..24], "test-password-123");
        using var anonymous = new VaultApiClient(fixture.CoordinatorUrl, accessToken: null);
        var auth = await anonymous.RegisterAsync(credentials.Username, credentials.Password, Token);
        return (new VaultApiClient(fixture.CoordinatorUrl, auth.AccessToken), credentials);
    }

    /// <summary>
    /// Makes the fixture's database refuse connections and drops the open ones, as if the
    /// database server went away; or lets connections in again.
    /// </summary>
    private async Task SetDatabaseAvailableAsync(bool available)
    {
        var database = new NpgsqlConnectionStringBuilder(fixture.ConnectionString).Database!;
        var admin = new NpgsqlConnectionStringBuilder(fixture.ConnectionString) { Database = "postgres", Pooling = false };
        await using var connection = new NpgsqlConnection(admin.ConnectionString);
        await connection.OpenAsync(CancellationToken.None);

        // Database names cannot be parameters; this one is generated by PostgresTestServer.
        var allow = available ? "true" : "false";
        await using (var alter = new NpgsqlCommand($"ALTER DATABASE \"{database}\" ALLOW_CONNECTIONS {allow}", connection))
        {
            await alter.ExecuteNonQueryAsync(CancellationToken.None);
        }

        if (!available)
        {
            await using var terminate = new NpgsqlCommand(
                "SELECT pg_terminate_backend(pid) FROM pg_stat_activity WHERE datname = @database",
                connection);
            terminate.Parameters.AddWithValue("database", database);
            await terminate.ExecuteNonQueryAsync(CancellationToken.None);
        }
    }
}