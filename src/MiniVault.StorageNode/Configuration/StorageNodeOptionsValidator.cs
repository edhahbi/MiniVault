using Microsoft.Extensions.Options;

namespace MiniVault.StorageNode.Configuration;

public sealed class StorageNodeOptionsValidator : IValidateOptions<StorageNodeOptions>
{
    public ValidateOptionsResult Validate(string? name, StorageNodeOptions options)
    {
        var failures = new List<string>();

        if (string.IsNullOrWhiteSpace(options.AdvertisedHost))
        {
            failures.Add("Node:AdvertisedHost is required.");
        }

        if (options.AdvertisedHost.Length > 255)
        {
            failures.Add("Node:AdvertisedHost must be at most 255 characters.");
        }

        if (options.TcpPort is < 0 or > 65535)
        {
            failures.Add("Node:TcpPort must be between 0 and 65535.");
        }

        if (string.IsNullOrWhiteSpace(options.DataDirectory))
        {
            failures.Add("Node:DataDirectory is required.");
        }

        if (!Uri.TryCreate(options.CoordinatorUrl, UriKind.Absolute, out var coordinatorUri)
            || (coordinatorUri.Scheme != Uri.UriSchemeHttp && coordinatorUri.Scheme != Uri.UriSchemeHttps))
        {
            failures.Add("Node:CoordinatorUrl must be an absolute HTTP or HTTPS URL.");
        }

        if (string.IsNullOrWhiteSpace(options.ClusterSecret))
        {
            failures.Add("Node:ClusterSecret is required.");
        }

        if (options.CapacityBytes < 0)
        {
            failures.Add("Node:CapacityBytes cannot be negative.");
        }

        if (options.MaxBlockSizeBytes <= 0)
        {
            failures.Add("Node:MaxBlockSizeBytes must be positive.");
        }

        if (options.MaxPayloadBytes < options.MaxBlockSizeBytes + 1024)
        {
            failures.Add("Node:MaxPayloadBytes must be at least MaxBlockSizeBytes + 1024.");
        }

        if (options.MaxConnections <= 0)
        {
            failures.Add("Node:MaxConnections must be positive.");
        }

        if (options.HeartbeatIntervalSeconds <= 0)
        {
            failures.Add("Node:HeartbeatIntervalSeconds must be positive.");
        }

        if (options.ConnectionIdleTimeoutSeconds <= 0)
        {
            failures.Add("Node:ConnectionIdleTimeoutSeconds must be positive.");
        }

        return failures.Count == 0
            ? ValidateOptionsResult.Success
            : ValidateOptionsResult.Fail(failures);
    }
}
