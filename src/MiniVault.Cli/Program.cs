using MiniVault.Cli;

try
{
    var options = CliOptions.Parse(args);
    if (options.ShowHelp)
    {
        CliOptions.PrintHelp();
        return 0;
    }

    if (options.ShowVersion)
    {
        CliOutput.Info(CliOptions.Version);
        return 0;
    }

    using var cancellation = new CancellationTokenSource();
    var shell = new InteractiveShell(new SessionStore(options.SessionPath), options.Server);

    if (options.Command is { Count: > 0 } command)
    {
        Console.CancelKeyPress += (_, eventArgs) =>
        {
            eventArgs.Cancel = true;
            cancellation.Cancel();
        };

        return await shell.ExecuteOnceAsync(command, cancellation.Token);
    }

    return await shell.RunAsync(cancellation.Token);
}
catch (CliException exception)
{
    CliOutput.Error(exception.Message);
    return 2;
}
