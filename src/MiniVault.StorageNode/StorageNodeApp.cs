using Microsoft.Extensions.Options;

using MiniVault.Protocol.Transfer;
using MiniVault.StorageNode.Blocks;
using MiniVault.StorageNode.Configuration;
using MiniVault.StorageNode.Heartbeat;
using MiniVault.StorageNode.Tcp;

namespace MiniVault.StorageNode;

public static class StorageNodeApp
{
    public static IHost BuildHost(string[] args, Action<HostApplicationBuilder>? configure = null)
    {
        var builder = Host.CreateApplicationBuilder(args);
        AddServices(builder);
        configure?.Invoke(builder);
        return builder.Build();
    }

    public static Task RunAsync(string[] args) => BuildHost(args).RunAsync();

    private static void AddServices(HostApplicationBuilder builder)
    {
        builder.Services
            .AddOptions<StorageNodeOptions>()
            .Bind(builder.Configuration.GetSection(StorageNodeOptions.SectionName))
            .ValidateOnStart();

        builder.Services.AddSingleton<IValidateOptions<StorageNodeOptions>, StorageNodeOptionsValidator>();
        builder.Services.AddSingleton(TimeProvider.System);
        builder.Services.AddSingleton<IBlockFileSystem, PhysicalBlockFileSystem>();
        builder.Services.AddSingleton<BlockStore>();
        builder.Services.AddSingleton<NodeIdentity>();

        builder.Services.AddSingleton(sp =>
        {
            var options = sp.GetRequiredService<IOptions<StorageNodeOptions>>().Value;
            return new BlockTransferClient(options.MaxPayloadBytes);
        });

        builder.Services.AddHttpClient("coordinator", (sp, client) =>
        {
            var options = sp.GetRequiredService<IOptions<StorageNodeOptions>>().Value;
            client.BaseAddress = new Uri(options.CoordinatorUrl.TrimEnd('/') + "/");
            client.Timeout = TimeSpan.FromSeconds(10);
        });

        builder.Services.AddSingleton<CoordinatorClient>();
        builder.Services.AddSingleton<TcpBlockServer>();
        builder.Services.AddHostedService(sp => sp.GetRequiredService<TcpBlockServer>());
        builder.Services.AddSingleton<HeartbeatService>();
        builder.Services.AddHostedService(sp => sp.GetRequiredService<HeartbeatService>());
    }
}