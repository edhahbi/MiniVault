using System.CommandLine;
using MiniVault.Cli;

using var cancellation = new CancellationTokenSource();
Console.CancelKeyPress += (_, eventArgs) =>
{
    eventArgs.Cancel = true;
    cancellation.Cancel();
};

var root = CliCommands.BuildRoot();
return await root.Parse(args).InvokeAsync(cancellationToken: cancellation.Token);
