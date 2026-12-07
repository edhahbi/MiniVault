using Microsoft.Extensions.Options;

namespace MiniVault.Coordinator.Configuration;

public sealed class ClusterOptions
{
    public const string SectionName = "Cluster";

    public int ReplicationFactor { get; set; } = 2;

    public int BlockSizeBytes { get; set; } = 4 * 1024 * 1024;

    public int HeartbeatIntervalSeconds { get; set; } = 2;

    public int SuspectAfterSeconds { get; set; } = 6;

    public int OfflineAfterSeconds { get; set; } = 15;

    public int MaxConcurrentRepairs { get; set; } = 2;

    public int RepairScanIntervalSeconds { get; set; } = 2;

    public int RepairRetryDelaySeconds { get; set; } = 10;

    public int NodeMonitorIntervalSeconds { get; set; } = 1;

    public int CleanupIntervalSeconds { get; set; } = 30;

    public int StaleUploadMinutes { get; set; } = 30;

    public int MaxRepairOperationsPerScan { get; set; } = 10;

    public long MaxFileSizeBytes { get; set; } = 10L * 1024 * 1024 * 1024;

    public string SharedSecret { get; set; } = string.Empty;

    public string[] AllowedNodeHosts { get; set; } = [];
}

public sealed class JwtOptions
{
    public const string SectionName = "Jwt";

    public string Issuer { get; set; } = "MiniVault";

    public string Audience { get; set; } = "MiniVault.Clients";

    public string SigningKey { get; set; } = string.Empty;

    public int AccessTokenMinutes { get; set; } = 480;
}

public sealed class AdminOptions
{
    public const string SectionName = "Admin";

    public string Username { get; set; } = "admin";

    public string Password { get; set; } = string.Empty;
}

/// <summary>Protects the aggregate health endpoint used by the monitoring stack.</summary>
public sealed class MonitoringOptions
{
    public const string SectionName = "Monitoring";

    public const string HealthTokenHeader = "X-MiniVault-Monitoring-Token";

    /// <summary>
    /// When empty, the health endpoint is anonymous and exposes aggregate counts only.
    /// Set a shared secret on any deployment that is reachable beyond a private monitoring network.
    /// </summary>
    public string HealthToken { get; set; } = string.Empty;
}

public sealed class MonitoringOptionsValidator : IValidateOptions<MonitoringOptions>
{
    public ValidateOptionsResult Validate(string? name, MonitoringOptions options)
    {
        if (options.HealthToken.Length > 0 && options.HealthToken.Length < 16)
        {
            return ValidateOptionsResult.Fail(
                "Monitoring:HealthToken must be at least 16 characters when configured.");
        }

        return ValidateOptionsResult.Success;
    }
}

public sealed class ClusterOptionsValidator : IValidateOptions<ClusterOptions>
{
    public ValidateOptionsResult Validate(string? name, ClusterOptions options)
    {
        var failures = new List<string>();

        if (options.ReplicationFactor < 1)
        {
            failures.Add("Cluster:ReplicationFactor must be at least 1.");
        }

        if (options.BlockSizeBytes <= 0)
        {
            failures.Add("Cluster:BlockSizeBytes must be positive.");
        }

        if (options.SuspectAfterSeconds <= options.HeartbeatIntervalSeconds)
        {
            failures.Add("Cluster:SuspectAfterSeconds must be greater than HeartbeatIntervalSeconds.");
        }

        if (options.OfflineAfterSeconds <= options.SuspectAfterSeconds)
        {
            failures.Add("Cluster:OfflineAfterSeconds must be greater than SuspectAfterSeconds.");
        }

        if (options.MaxConcurrentRepairs <= 0)
        {
            failures.Add("Cluster:MaxConcurrentRepairs must be positive.");
        }

        if (options.RepairScanIntervalSeconds <= 0
            || options.NodeMonitorIntervalSeconds <= 0
            || options.CleanupIntervalSeconds <= 0)
        {
            failures.Add("Cluster background intervals must be positive.");
        }

        if (options.MaxFileSizeBytes <= 0)
        {
            failures.Add("Cluster:MaxFileSizeBytes must be positive.");
        }

        if (string.IsNullOrWhiteSpace(options.SharedSecret))
        {
            failures.Add("Cluster:SharedSecret is required.");
        }

        return failures.Count == 0
            ? ValidateOptionsResult.Success
            : ValidateOptionsResult.Fail(failures);
    }
}

public sealed class JwtOptionsValidator : IValidateOptions<JwtOptions>
{
    public ValidateOptionsResult Validate(string? name, JwtOptions options)
    {
        var failures = new List<string>();

        if (string.IsNullOrWhiteSpace(options.Issuer))
        {
            failures.Add("Jwt:Issuer is required.");
        }

        if (string.IsNullOrWhiteSpace(options.Audience))
        {
            failures.Add("Jwt:Audience is required.");
        }

        if (options.SigningKey.Length < 32)
        {
            failures.Add("Jwt:SigningKey must be at least 32 characters.");
        }

        if (options.AccessTokenMinutes <= 0)
        {
            failures.Add("Jwt:AccessTokenMinutes must be positive.");
        }

        return failures.Count == 0
            ? ValidateOptionsResult.Success
            : ValidateOptionsResult.Fail(failures);
    }
}

public sealed class AdminOptionsValidator : IValidateOptions<AdminOptions>
{
    public ValidateOptionsResult Validate(string? name, AdminOptions options)
    {
        var failures = new List<string>();

        if (!Application.Common.Validation.IsValidUsername(options.Username))
        {
            failures.Add("Admin:Username must be 3-32 characters and contain only letters, digits, '.', '_' or '-'.");
        }

        if (!Application.Common.Validation.IsValidPassword(options.Password))
        {
            failures.Add("Admin:Password must be 8-128 characters.");
        }

        return failures.Count == 0
            ? ValidateOptionsResult.Success
            : ValidateOptionsResult.Fail(failures);
    }
}
