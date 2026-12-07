using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Extensions.Options;
using MiniVault.Protocol.Contracts;
using MiniVault.StorageNode.Configuration;

namespace MiniVault.StorageNode.Heartbeat;

/// <summary>HTTP client for the Coordinator's node control endpoints.</summary>
public sealed class CoordinatorClient
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);
    private const string ClientName = "coordinator";

    private readonly IHttpClientFactory httpClientFactory;
    private readonly StorageNodeOptions options;
    private readonly ILogger<CoordinatorClient> logger;

    public CoordinatorClient(
        IHttpClientFactory httpClientFactory,
        IOptions<StorageNodeOptions> options,
        ILogger<CoordinatorClient> logger)
    {
        this.httpClientFactory = httpClientFactory;
        this.options = options.Value;
        this.logger = logger;
    }

    public Task<NodeRegistrationResponse?> RegisterAsync(
        NodeRegistrationRequest request,
        CancellationToken cancellationToken) =>
        PostAsync<NodeRegistrationRequest, NodeRegistrationResponse>(
            "api/cluster/nodes/register",
            request,
            cancellationToken);

    public Task<NodeHeartbeatResponse?> HeartbeatAsync(
        NodeHeartbeatRequest request,
        CancellationToken cancellationToken) =>
        PostAsync<NodeHeartbeatRequest, NodeHeartbeatResponse>(
            "api/cluster/nodes/heartbeat",
            request,
            cancellationToken);

    private async Task<TResponse?> PostAsync<TRequest, TResponse>(
        string path,
        TRequest request,
        CancellationToken cancellationToken)
    {
        try
        {
            using var httpClient = httpClientFactory.CreateClient(ClientName);
            httpClient.DefaultRequestHeaders.TryAddWithoutValidation(
                "X-Cluster-Secret",
                options.ClusterSecret);

            using var response = await httpClient.PostAsJsonAsync(path, request, JsonOptions, cancellationToken);
            if (!response.IsSuccessStatusCode)
            {
                var body = await response.Content.ReadAsStringAsync(cancellationToken);
                StorageNodeLog.CoordinatorRequestFailed(logger, path, (int)response.StatusCode, Truncate(body, 512));
                return default;
            }

            return await response.Content.ReadFromJsonAsync<TResponse>(JsonOptions, cancellationToken);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception exception) when (exception is HttpRequestException or TaskCanceledException)
        {
            StorageNodeLog.CoordinatorUnreachable(logger, path, exception);
            return default;
        }
    }

    private static string Truncate(string value, int maxLength) =>
        value.Length <= maxLength ? value : value[..maxLength];
}
