namespace MiniVault.Protocol.Endpoints;

/// <summary>A reachable Storage Node transfer endpoint.</summary>
public readonly record struct NodeEndpoint(string Host, int Port)
{
    public bool IsValid =>
        !string.IsNullOrWhiteSpace(Host)
        && Host.Length <= 255
        && Port is > 0 and <= 65535;

    public override string ToString() => $"{Host}:{Port}";
}
