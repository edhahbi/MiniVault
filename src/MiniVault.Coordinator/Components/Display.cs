using MiniVault.Protocol.Contracts;

namespace MiniVault.Coordinator.Components;

public static class Display
{
    private static readonly string[] Units = ["B", "KiB", "MiB", "GiB", "TiB", "PiB"];

    public static string Bytes(long bytes)
    {
        double value = bytes;
        var unit = 0;
        while (value >= 1024 && unit < Units.Length - 1)
        {
            value /= 1024;
            unit++;
        }

        return unit == 0
            ? $"{bytes} B"
            : $"{value:0.#} {Units[unit]}";
    }

    public static string Percent(long used, long total) =>
        total <= 0 ? "0%" : $"{Math.Round((double)used / total * 100, 1):0.#}%";

    public static string Age(DateTimeOffset timestamp, TimeProvider clock)
    {
        if (timestamp == default)
        {
            return "never";
        }

        var age = clock.GetUtcNow() - timestamp;
        if (age.TotalSeconds < 0)
        {
            return "just now";
        }

        if (age.TotalSeconds < 5)
        {
            return "just now";
        }

        if (age.TotalSeconds < 60)
        {
            return $"{age.TotalSeconds:0}s ago";
        }

        if (age.TotalMinutes < 60)
        {
            return $"{age.TotalMinutes:0}m ago";
        }

        if (age.TotalHours < 24)
        {
            return $"{age.TotalHours:0.#}h ago";
        }

        return $"{age.TotalDays:0.#}d ago";
    }

    public static string ShortId(Guid id) => id.ToString("N")[..8];

    public static string StatusBadge(NodeStatus status) => status switch
    {
        NodeStatus.Healthy => "badge-soft-success",
        NodeStatus.Suspect => "badge-soft-warning",
        NodeStatus.Offline => "badge-soft-danger",
        NodeStatus.Draining => "badge-soft-info",
        _ => "badge-soft-secondary",
    };

    public static string StatusBadge(FileStatus status) => status switch
    {
        FileStatus.Available => "badge-soft-success",
        FileStatus.Uploading => "badge-soft-info",
        FileStatus.Deleting => "badge-soft-warning",
        FileStatus.Failed => "badge-soft-danger",
        _ => "badge-soft-secondary",
    };

    public static string StatusBadge(ReplicaState state) => state switch
    {
        ReplicaState.Healthy => "badge-soft-success",
        ReplicaState.Suspected => "badge-soft-warning",
        ReplicaState.Missing => "badge-soft-danger",
        ReplicaState.Copying => "badge-soft-info",
        _ => "badge-soft-secondary",
    };

    public static string StatusBadge(RepairStatus status) => status switch
    {
        RepairStatus.Completed => "badge-soft-success",
        RepairStatus.Copying => "badge-soft-info",
        RepairStatus.Pending => "badge-soft-warning",
        RepairStatus.Failed => "badge-soft-danger",
        _ => "badge-soft-secondary",
    };
}
