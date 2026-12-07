using System.Diagnostics;
using System.Globalization;
using System.Net;
using MiniVault.Protocol.Checksums;
using MiniVault.Protocol.Contracts;

namespace MiniVault.Cli;

/// <summary>Read-eval-print loop for the MiniVault vault and cluster commands.</summary>
public sealed class InteractiveShell
{
    private const string DefaultServer = "http://localhost:5000";

    private readonly SessionStore sessionStore;
    private readonly bool interactive;

    private string server;
    private string? accessToken;
    private string? username;
    private string workingDirectory = VaultPathResolver.Root;
    private CancellationTokenSource? activeCommand;

    public InteractiveShell(SessionStore sessionStore, string? server)
    {
        this.sessionStore = sessionStore;
        interactive = CliOutput.IsInteractive;

        var saved = sessionStore.Load();
        this.server = ValidateServer(
            server
            ?? Environment.GetEnvironmentVariable("MINIVAULT_COORDINATOR")
            ?? saved?.Server
            ?? DefaultServer);

        if (saved is not null && saved.ExpiresAt > DateTimeOffset.UtcNow)
        {
            accessToken = saved.AccessToken;
            username = saved.Username;
        }
    }

    private string Prompt => username is null
        ? $"minivault:{workingDirectory}> "
        : $"{username}@minivault:{workingDirectory}> ";

    public async Task<int> RunAsync(CancellationToken cancellationToken)
    {
        if (interactive)
        {
            PrintBanner();
        }

        var interrupted = false;
        ConsoleCancelEventHandler handler = (_, eventArgs) =>
        {
            eventArgs.Cancel = true;
            interrupted = true;
            activeCommand?.Cancel();
        };

        Console.CancelKeyPress += handler;
        try
        {
            while (!cancellationToken.IsCancellationRequested)
            {
                if (interactive)
                {
                    Console.Write(Prompt);
                }

                var line = Console.ReadLine();
                if (line is null)
                {
                    if (interrupted)
                    {
                        interrupted = false;
                        if (interactive)
                        {
                            Console.WriteLine();
                        }

                        continue;
                    }

                    break;
                }

                interrupted = false;
                if (string.IsNullOrWhiteSpace(line))
                {
                    continue;
                }

                using var commandCancellation =
                    CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
                activeCommand = commandCancellation;
                try
                {
                    if (!await ExecuteAsync(ShellCommand.Parse(line), commandCancellation.Token))
                    {
                        break;
                    }
                }
                catch (OperationCanceledException)
                {
                    CliOutput.Warn("Cancelled.");
                }
                catch (Exception exception) when (IsExpected(exception))
                {
                    CliOutput.Error(Describe(exception));
                }
                finally
                {
                    activeCommand = null;
                }
            }
        }
        finally
        {
            Console.CancelKeyPress -= handler;
        }

        return 0;
    }

    public async Task<int> ExecuteOnceAsync(
        IReadOnlyList<string> command,
        CancellationToken cancellationToken)
    {
        try
        {
            var parsed = new ShellCommand(
                command[0].ToLowerInvariant(),
                command.Skip(1).ToArray());
            await ExecuteAsync(parsed, cancellationToken);
            return 0;
        }
        catch (OperationCanceledException)
        {
            CliOutput.Warn("Cancelled.");
            return 130;
        }
        catch (Exception exception) when (IsExpected(exception))
        {
            CliOutput.Error(Describe(exception));
            return 1;
        }
    }

    private async Task<bool> ExecuteAsync(ShellCommand command, CancellationToken cancellationToken)
    {
        switch (command.Name)
        {
            case "help" or "?":
                ShowHelp();
                return true;
            case "exit" or "quit":
                return false;
            case "clear":
                if (interactive)
                {
                    Console.Clear();
                }

                return true;
            case "pwd":
                CliOutput.Info(workingDirectory);
                return true;
            case "connect" or "server":
                Connect(command);
                return true;
            case "login":
                await AuthenticateAsync(command, register: false, cancellationToken);
                return true;
            case "register":
                await AuthenticateAsync(command, register: true, cancellationToken);
                return true;
            case "logout":
                Logout();
                return true;
            case "whoami":
                await WhoAmIAsync(cancellationToken);
                return true;
            case "status":
                await ShowStatusAsync(cancellationToken);
                return true;
            case "cd":
                await ChangeDirectoryAsync(command, cancellationToken);
                return true;
            case "ls" or "dir":
                await ListAsync(command, cancellationToken);
                return true;
            case "mkdir":
                await MakeDirectoryAsync(command, cancellationToken);
                return true;
            case "put" or "upload":
                await UploadAsync(command, cancellationToken);
                return true;
            case "get" or "download":
                await DownloadAsync(command, cancellationToken);
                return true;
            case "rm" or "delete":
                await DeleteAsync(command, cancellationToken);
                return true;
            case "info":
                await ShowInfoAsync(command, cancellationToken);
                return true;
            default:
                throw new CliException(
                    $"Unknown command '{command.Name}'. Type 'help' for the command list.");
        }
    }

    private void Connect(ShellCommand command)
    {
        var target = ArgumentAt(command, 0);
        if (target is null)
        {
            CliOutput.Info($"Server: {server}");
            return;
        }

        var resolved = ValidateServer(target);
        if (resolved == server)
        {
            CliOutput.Info($"Already connected to {server}.");
            return;
        }

        server = resolved;
        accessToken = null;
        username = null;
        sessionStore.Clear();
        CliOutput.Success($"Connected to {server}. Sign in with 'login <username>'.");
    }

    private async Task AuthenticateAsync(
        ShellCommand command,
        bool register,
        CancellationToken cancellationToken)
    {
        var name = ArgumentAt(command, 0) ?? CliPrompt.Ask("Username: ");
        if (string.IsNullOrWhiteSpace(name))
        {
            throw new CliException("A username is required.");
        }

        var password = ArgumentAt(command, 1) ?? CliPrompt.ReadPassword("Password: ");
        if (string.IsNullOrEmpty(password))
        {
            throw new CliException("A password is required.");
        }

        using var api = new VaultApiClient(server, accessToken: null);
        var auth = register
            ? await api.RegisterAsync(name, password, cancellationToken)
            : await api.LoginAsync(name, password, cancellationToken);

        accessToken = auth.AccessToken;
        username = auth.User.Username;
        sessionStore.Save(new Session(server, auth.AccessToken, auth.ExpiresAt, auth.User.Username));
        CliOutput.Success(
            $"{(register ? "Created account and signed in as" : "Signed in as")} "
            + $"{auth.User.Username} at {server}.");
    }

    private void Logout()
    {
        sessionStore.Clear();
        accessToken = null;
        username = null;
        CliOutput.Success("Signed out.");
    }

    private async Task WhoAmIAsync(CancellationToken cancellationToken)
    {
        using var api = CreateAuthenticatedClient();
        var user = await api.GetCurrentUserAsync(cancellationToken);

        CliOutput.Info($"User:     {user.Username}{(user.IsAdmin ? " (administrator)" : string.Empty)}");
        CliOutput.Info($"Id:       {user.Id:D}");
        CliOutput.Info($"Server:   {server}");
    }

    private async Task ShowStatusAsync(CancellationToken cancellationToken)
    {
        using var api = CreateAuthenticatedClient();
        var user = await api.GetCurrentUserAsync(cancellationToken);
        var cluster = await api.GetClusterStatusAsync(cancellationToken);

        CliOutput.Info($"Server:       {server}");
        CliOutput.Info(
            $"Signed in:    {user.Username}{(user.IsAdmin ? " (administrator)" : string.Empty)}");
        CliOutput.Info(
            $"Nodes:        {cluster.NodesHealthy} healthy, "
            + $"{cluster.NodesSuspect} suspect, {cluster.NodesOffline} offline");
        CliOutput.Info(
            $"Capacity:     {CliOutput.Bytes(cluster.UsedCapacityBytes)} used of "
            + $"{CliOutput.Bytes(cluster.TotalCapacityBytes)}");
        CliOutput.Info(
            $"Content:      {cluster.Files} file(s), {cluster.Blocks} block(s), "
            + $"{cluster.HealthyReplicas} healthy replica(s)");
        CliOutput.Info(
            $"Replication:  {cluster.UnderReplicatedBlocks} under-replicated, "
            + $"{cluster.LostBlocks} lost block(s)");
    }

    private async Task ChangeDirectoryAsync(
        ShellCommand command,
        CancellationToken cancellationToken)
    {
        var target = VaultPathResolver.Resolve(
            workingDirectory,
            ArgumentAt(command, 0));

        if (target == VaultPathResolver.Root)
        {
            workingDirectory = target;
            return;
        }

        using var api = CreateAuthenticatedClient();
        var directory = await api.GetDirectoryByPathAsync(target, cancellationToken);
        workingDirectory = directory.Path;
    }

    private async Task ListAsync(ShellCommand command, CancellationToken cancellationToken)
    {
        var target = VaultPathResolver.Resolve(
            workingDirectory,
            ArgumentAt(command, 0));

        using var api = CreateAuthenticatedClient();
        var listing = await api.ListByPathAsync(target, cancellationToken);
        PrintListing(listing);
    }

    private async Task MakeDirectoryAsync(
        ShellCommand command,
        CancellationToken cancellationToken)
    {
        var target = VaultPathResolver.Resolve(
            workingDirectory,
            RequireArgument(command, "mkdir <path>"));

        using var api = CreateAuthenticatedClient();
        var directory = await api.CreateDirectoryAsync(target, cancellationToken);
        CliOutput.Success($"Created {directory.Path}");
    }

    private async Task UploadAsync(ShellCommand command, CancellationToken cancellationToken)
    {
        var localPath = RequireArgument(command, "put <localPath> [remotePath]");
        var info = new FileInfo(localPath);
        if (!info.Exists)
        {
            throw new CliException($"Local file '{localPath}' was not found.");
        }

        var remotePath = VaultPathResolver.ResolveUploadPath(
            workingDirectory,
            info.Name,
            ArgumentAt(command, 1));

        using var api = CreateAuthenticatedClient();
        await using var stream = new FileStream(
            info.FullName,
            FileMode.Open,
            FileAccess.Read,
            FileShare.Read,
            bufferSize: 64 * 1024,
            FileOptions.Asynchronous | FileOptions.SequentialScan);

        CliOutput.Info($"Uploading {info.Name} ({CliOutput.Bytes(info.Length)}) to {remotePath}");
        using var progress = new TransferProgress("upload", info.Length);
        var started = Stopwatch.StartNew();
        var file = await api.UploadAsync(
            remotePath,
            stream,
            info.Length,
            progress.Report,
            cancellationToken);
        progress.Complete();

        var blocks = file.Blocks?.Count ?? 0;
        var replicas = file.Blocks?.Sum(block => block.Replicas.Count) ?? 0;
        CliOutput.Success(
            $"Uploaded {file.Path} ({CliOutput.Bytes(file.Size)}, {blocks} block(s), "
            + $"{replicas} replica(s)) in {started.Elapsed.TotalSeconds:0.#}s.");
        CliOutput.Info($"File id: {file.Id:D}");
        CliOutput.Info($"SHA-256: {file.ContentHash}");
    }

    private async Task DownloadAsync(ShellCommand command, CancellationToken cancellationToken)
    {
        var remotePath = VaultPathResolver.Resolve(
            workingDirectory,
            RequireArgument(command, "get <remotePath> [localPath]"));
        var localPath = VaultPathResolver.ResolveDownloadPath(
            remotePath,
            ArgumentAt(command, 1));

        using var api = CreateAuthenticatedClient();
        var file = await api.GetFileByPathAsync(remotePath, cancellationToken);

        var fullPath = Path.GetFullPath(localPath);
        var directory = Path.GetDirectoryName(fullPath);
        if (!string.IsNullOrEmpty(directory))
        {
            Directory.CreateDirectory(directory);
        }

        var temporaryPath = fullPath + ".part-" + Guid.NewGuid().ToString("N")[..8];
        CliOutput.Info($"Downloading {file.Path} ({CliOutput.Bytes(file.Size)}) to {localPath}");
        using var progress = new TransferProgress("download", file.Size);
        var started = Stopwatch.StartNew();

        try
        {
            await using (var stream = new FileStream(
                temporaryPath,
                FileMode.CreateNew,
                FileAccess.Write,
                FileShare.None,
                bufferSize: 64 * 1024,
                FileOptions.Asynchronous))
            {
                await api.DownloadAsync(
                    file.Id,
                    stream,
                    (done, _) => progress.Report(done),
                    cancellationToken);
            }

            progress.Complete();
            var actualHash = await Sha256Checksum.ComputeFileAsync(temporaryPath, cancellationToken);
            if (Sha256Checksum.IsValid(file.ContentHash)
                && !string.Equals(actualHash, file.ContentHash, StringComparison.OrdinalIgnoreCase))
            {
                throw new CliException(
                    $"Downloaded file hash '{actualHash}' does not match the expected hash "
                    + $"'{file.ContentHash}'. The file was discarded.");
            }

            File.Move(temporaryPath, fullPath, overwrite: true);
            CliOutput.Success(
                $"Saved {localPath} ({CliOutput.Bytes(file.Size)}) "
                + $"in {started.Elapsed.TotalSeconds:0.#}s.");
            CliOutput.Info($"SHA-256 verified: {actualHash}");
        }
        catch
        {
            TryDelete(temporaryPath);
            throw;
        }
    }

    private async Task DeleteAsync(ShellCommand command, CancellationToken cancellationToken)
    {
        var path = VaultPathResolver.Resolve(
            workingDirectory,
            RequireArgument(command, "rm <path>"));

        using var api = CreateAuthenticatedClient();

        FileResponse file;
        try
        {
            file = await api.GetFileByPathAsync(path, cancellationToken);
        }
        catch (VaultApiException exception) when (exception.StatusCode == HttpStatusCode.NotFound)
        {
            try
            {
                await api.GetDirectoryByPathAsync(path, cancellationToken);
            }
            catch (VaultApiException directoryException)
                when (directoryException.StatusCode == HttpStatusCode.NotFound)
            {
                throw new CliException($"'{path}' was not found.");
            }

            throw new CliException(
                $"'{path}' is a directory. The Coordinator API does not delete directories.");
        }

        if (interactive)
        {
            var answer = CliPrompt.Ask(
                $"Delete {file.Path} ({CliOutput.Bytes(file.Size)})? [y/N] ");
            if (!answer.Equals("y", StringComparison.OrdinalIgnoreCase)
                && !answer.Equals("yes", StringComparison.OrdinalIgnoreCase))
            {
                CliOutput.Warn("Cancelled.");
                return;
            }
        }

        await api.DeleteFileAsync(file.Id, cancellationToken);
        CliOutput.Success($"Deleted {file.Path}.");
    }

    private async Task ShowInfoAsync(ShellCommand command, CancellationToken cancellationToken)
    {
        var path = VaultPathResolver.Resolve(
            workingDirectory,
            RequireArgument(command, "info <path>"));

        using var api = CreateAuthenticatedClient();

        try
        {
            var file = await api.GetFileByPathAsync(path, cancellationToken);
            PrintFileInfo(file);
            return;
        }
        catch (VaultApiException exception) when (exception.StatusCode == HttpStatusCode.NotFound)
        {
            // Not a file; fall through to the directory lookup.
        }

        var directory = await api.GetDirectoryByPathAsync(path, cancellationToken);
        CliOutput.Info($"Directory: {directory.Path}");
        CliOutput.Info($"  Id:      {directory.Id:D}");
        CliOutput.Info($"  Parent:  {directory.ParentId?.ToString("D") ?? "-"}");
        CliOutput.Info(
            $"  Created: {directory.CreatedAt.ToLocalTime().ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture)}");
    }

    private VaultApiClient CreateAuthenticatedClient()
    {
        if (accessToken is null || username is null)
        {
            throw new CliException(
                "Not signed in. Use 'login <username>' or 'register <username>'.");
        }

        return new VaultApiClient(server, accessToken);
    }

    private static string RequireArgument(ShellCommand command, string usage)
    {
        var value = ArgumentAt(command, 0);
        if (string.IsNullOrWhiteSpace(value))
        {
            throw new CliException($"Missing argument. Usage: {usage}");
        }

        return value;
    }

    private static string? ArgumentAt(ShellCommand command, int index) =>
        index < command.Arguments.Count ? command.Arguments[index] : null;

    private static string ValidateServer(string value)
    {
        if (!Uri.TryCreate(value, UriKind.Absolute, out var uri)
            || (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps))
        {
            throw new CliException($"'{value}' is not a valid HTTP Coordinator URL.");
        }

        return value.TrimEnd('/');
    }

    private static bool IsExpected(Exception exception) =>
        exception is CliException
            or VaultApiException
            or HttpRequestException
            or IOException
            or UnauthorizedAccessException;

    private string Describe(Exception exception) => exception switch
    {
        HttpRequestException http =>
            $"Could not reach the Coordinator at {server}: {http.Message}",
        _ => exception.Message,
    };

    private static void TryDelete(string path)
    {
        try
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
        catch (IOException)
        {
            // Best effort; a stale partial file is harmless.
        }
    }

    private static void PrintListing(DirectoryListingResponse listing)
    {
        CliOutput.Info(
            $"{listing.Directory.Path}  ({listing.Children.Count} "
            + $"entr{(listing.Children.Count == 1 ? "y" : "ies")})");

        if (listing.Children.Count == 0)
        {
            CliOutput.Info("  (empty)");
            return;
        }

        var rows = listing.Children
            .OrderBy(child => child.Type == "directory" ? 0 : 1)
            .ThenBy(child => child.Name, StringComparer.OrdinalIgnoreCase)
            .ToArray();

        var nameWidth = Math.Max(4, rows.Max(row => row.Name.Length));
        CliOutput.Info(
            $"  {"TYPE",-5} {"NAME".PadRight(nameWidth)} {"SIZE",10} {"STATUS",-10} CREATED");

        foreach (var child in rows)
        {
            var type = child.Type == "directory" ? "dir" : "file";
            var size = child.Size is { } bytes ? CliOutput.Bytes(bytes) : "-";
            var status = child.Status?.ToString() ?? "-";
            var created = child.CreatedAt.ToLocalTime()
                .ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture);
            CliOutput.Info(
                $"  {type,-5} {child.Name.PadRight(nameWidth)} {size,10} {status,-10} {created}");
        }
    }

    private static void PrintFileInfo(FileResponse file)
    {
        CliOutput.Info($"Path:      {file.Path}");
        CliOutput.Info($"Id:        {file.Id:D}");
        CliOutput.Info($"Owner:     {file.Owner}");
        CliOutput.Info($"Size:      {CliOutput.Bytes(file.Size)} ({file.Size} bytes)");
        CliOutput.Info($"Status:    {file.Status}");
        CliOutput.Info($"SHA-256:   {file.ContentHash ?? "-"}");
        CliOutput.Info(
            $"Created:   {file.CreatedAt.ToLocalTime().ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture)}");

        if (file.Blocks is not { Count: > 0 })
        {
            CliOutput.Info("Blocks:    none");
            return;
        }

        CliOutput.Info($"Blocks:    {file.Blocks.Count}");
        foreach (var block in file.Blocks.OrderBy(block => block.Index))
        {
            var replicas = string.Join(
                ", ",
                block.Replicas.Select(replica =>
                    $"{replica.Host}:{replica.Port} [{replica.NodeStatus}/{replica.State}]"));

            CliOutput.Info($"  #{block.Index} {CliOutput.Bytes(block.Size)} {block.Checksum ?? "-"}");
            CliOutput.Info($"     replicas: {(replicas.Length == 0 ? "none" : replicas)}");
        }
    }

    private static void ShowHelp()
    {
        CliOutput.Info("Commands:");
        CliOutput.Info("  register <username> [password]  Create an account and sign in");
        CliOutput.Info("  login <username> [password]     Sign in and save the session");
        CliOutput.Info("  logout                          Forget the saved session");
        CliOutput.Info("  whoami                          Show the signed-in account");
        CliOutput.Info("  status                          Show the account and cluster health");
        CliOutput.Info("  cd [path]                       Change the working directory");
        CliOutput.Info("  pwd                             Print the working directory");
        CliOutput.Info("  ls [path]                       List a directory");
        CliOutput.Info("  mkdir <path>                    Create a directory");
        CliOutput.Info("  put <local> [remote]            Upload a file");
        CliOutput.Info("  get <remote> [local]            Download a file");
        CliOutput.Info("  rm <path>                       Delete a file");
        CliOutput.Info("  info <path>                     Show file or directory metadata");
        CliOutput.Info("  connect [url]                   Show or change the Coordinator URL");
        CliOutput.Info("  clear                           Clear the screen");
        CliOutput.Info("  exit                            Leave the shell");
        CliOutput.Info(string.Empty);
        CliOutput.Info("Aliases: upload=put, download=get, delete=rm, dir=ls.");
        CliOutput.Info("Paths are absolute or relative to the working directory; quotes are supported.");
    }

    private void PrintBanner()
    {
        CliOutput.Info("MiniVault interactive CLI");
        CliOutput.Info($"Server:    {server}");
        CliOutput.Info(username is null
            ? "Signed in: not signed in"
            : $"Signed in: {username}");
        CliOutput.Info("Type 'help' for commands, 'exit' to quit.");
    }
}
