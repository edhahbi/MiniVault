using System.CommandLine;
using System.Globalization;
using MiniVault.Cli.Transfer;
using MiniVault.Protocol.Contracts;
using MiniVault.Protocol.Tcp;
using MiniVault.Protocol.Transfer;

namespace MiniVault.Cli;

/// <summary>Wires the command-line grammar to the Coordinator and storage nodes.</summary>
public static class CliCommands
{
    private const string DefaultServer = "http://localhost:5000";

    public static RootCommand BuildRoot()
    {
        var serverOption = new Option<string>("--server", "-s")
        {
            Description = "Coordinator base URL. Defaults to MINIVAULT_COORDINATOR or the saved session.",
            Recursive = true,
        };

        var root = new RootCommand("MiniVault distributed storage client.");
        root.Add(serverOption);
        root.Add(BuildLoginCommand(serverOption));
        root.Add(BuildRegisterCommand(serverOption));
        root.Add(BuildLogoutCommand());
        root.Add(BuildMkdirCommand(serverOption));
        root.Add(BuildListCommand(serverOption));
        root.Add(BuildUploadCommand(serverOption));
        root.Add(BuildDownloadCommand(serverOption));
        root.Add(BuildDeleteCommand(serverOption));
        root.Add(BuildStatusCommand(serverOption));

        return root;
    }

    private static Command BuildLoginCommand(Option<string> serverOption)
    {
        var usernameOption = new Option<string>("--username", "-u")
        {
            Description = "Account name. The command prompts when omitted.",
        };

        var passwordOption = new Option<string>("--password", "-p")
        {
            Description = "Password. The command prompts when omitted.",
        };

        var command = new Command("login", "Sign in and save a session token.");
        command.Add(usernameOption);
        command.Add(passwordOption);
        command.SetAction(Run(async (parseResult, cancellationToken) =>
        {
            var store = new SessionStore();
            var server = ResolveServer(parseResult.GetValue(serverOption), store.Load()?.Server);
            var username = parseResult.GetValue(usernameOption) ?? CliPrompt.Ask("Username: ");
            var password = parseResult.GetValue(passwordOption) ?? CliPrompt.ReadPassword("Password: ");

            using var api = new VaultApiClient(server, accessToken: null);
            var auth = await api.LoginAsync(username, password, cancellationToken);
            store.Save(new Session(server, auth.AccessToken, auth.ExpiresAt, auth.User.Username));
            CliOutput.Success($"Signed in as {auth.User.Username} at {server}.");
        }));

        return command;
    }

    private static Command BuildRegisterCommand(Option<string> serverOption)
    {
        var usernameOption = new Option<string>("--username", "-u")
        {
            Description = "Account name. The command prompts when omitted.",
        };

        var passwordOption = new Option<string>("--password", "-p")
        {
            Description = "Password. The command prompts when omitted.",
        };

        var command = new Command("register", "Create an account and save a session token.");
        command.Add(usernameOption);
        command.Add(passwordOption);
        command.SetAction(Run(async (parseResult, cancellationToken) =>
        {
            var store = new SessionStore();
            var server = ResolveServer(parseResult.GetValue(serverOption), store.Load()?.Server);
            var username = parseResult.GetValue(usernameOption) ?? CliPrompt.Ask("Username: ");
            var password = parseResult.GetValue(passwordOption) ?? CliPrompt.ReadPassword("Password: ");

            using var api = new VaultApiClient(server, accessToken: null);
            var auth = await api.RegisterAsync(username, password, cancellationToken);
            store.Save(new Session(server, auth.AccessToken, auth.ExpiresAt, auth.User.Username));
            CliOutput.Success($"Created account {auth.User.Username} and signed in at {server}.");
        }));

        return command;
    }

    private static Command BuildLogoutCommand()
    {
        var command = new Command("logout", "Forget the saved session token.");
        command.SetAction(Run((_, _) =>
        {
            new SessionStore().Clear();
            CliOutput.Success("Signed out.");
            return Task.CompletedTask;
        }));

        return command;
    }

    private static Command BuildMkdirCommand(Option<string> serverOption)
    {
        var pathArgument = new Argument<string>("path")
        {
            Description = "Vault path to create, for example /documents/2026.",
        };

        var command = new Command("mkdir", "Create a directory in the vault.");
        command.Add(pathArgument);
        command.SetAction(Run(async (parseResult, cancellationToken) =>
        {
            var (api, _) = CreateAuthenticatedClient(parseResult, serverOption);
            using (api)
            {
                var directory = await api.CreateDirectoryAsync(
                    parseResult.GetRequiredValue(pathArgument),
                    cancellationToken);
                CliOutput.Success($"Created {directory.Path}");
            }
        }));

        return command;
    }

    private static Command BuildListCommand(Option<string> serverOption)
    {
        var pathArgument = new Argument<string>("path")
        {
            Description = "Directory to list (default: /).",
            DefaultValueFactory = _ => "/",
        };

        var command = new Command("ls", "List a directory.");
        command.Add(pathArgument);
        command.SetAction(Run(async (parseResult, cancellationToken) =>
        {
            var path = parseResult.GetValue(pathArgument) ?? "/";
            var (api, _) = CreateAuthenticatedClient(parseResult, serverOption);
            using (api)
            {
                var directory = await api.GetDirectoryByPathAsync(path, cancellationToken);
                var listing = await api.ListDirectoryAsync(directory.Id, cancellationToken);
                PrintListing(listing);
            }
        }));

        return command;
    }

    private static Command BuildUploadCommand(Option<string> serverOption)
    {
        var localPathArgument = new Argument<string>("localPath")
        {
            Description = "Local file to upload.",
        };

        var remotePathArgument = new Argument<string?>("remotePath")
        {
            Description = "Destination vault path (default: /<file name>).",
        };

        var command = new Command("upload", "Upload a file as fixed-size replicated blocks.");
        command.Add(localPathArgument);
        command.Add(remotePathArgument);
        command.SetAction(Run(async (parseResult, cancellationToken) =>
        {
            var localPath = parseResult.GetRequiredValue(localPathArgument);
            var remotePath = parseResult.GetValue(remotePathArgument);
            if (string.IsNullOrWhiteSpace(remotePath))
            {
                remotePath = "/" + Path.GetFileName(localPath);
            }
            else if (!remotePath.StartsWith('/'))
            {
                remotePath = "/" + remotePath;
            }

            var info = new FileInfo(localPath);
            if (!info.Exists)
            {
                throw new CliException($"Local file '{localPath}' was not found.");
            }

            var (api, _) = CreateAuthenticatedClient(parseResult, serverOption);
            using (api)
            {
                CliOutput.Info(
                    $"Uploading {Path.GetFileName(localPath)} ({CliOutput.Bytes(info.Length)}) "
                    + $"to {remotePath}");

                var uploader = new VaultUploader(new BlockTransferClient());
                var result = await uploader.UploadAsync(
                    api,
                    localPath,
                    remotePath,
                    message => CliOutput.Info("  " + message),
                    cancellationToken);

                var replicaCount = result.File.Blocks?.Sum(b => b.Replicas.Count) ?? 0;
                CliOutput.Success(
                    $"Uploaded {result.File.Path} ({CliOutput.Bytes(result.File.Size)}, "
                    + $"{result.BlockCount} block(s), {replicaCount} replica(s)) "
                    + $"in {result.Duration.TotalSeconds:0.#}s.");
                CliOutput.Info($"File id: {result.File.Id:D}");
                CliOutput.Info($"SHA-256: {result.File.ContentHash}");
            }
        }));

        return command;
    }

    private static Command BuildDownloadCommand(Option<string> serverOption)
    {
        var remotePathArgument = new Argument<string>("remotePath")
        {
            Description = "Vault path to download.",
        };

        var localPathArgument = new Argument<string?>("localPath")
        {
            Description = "Destination file (default: the vault file name).",
        };

        var command = new Command("download", "Download a file, trying replicas until a checksum matches.");
        command.Add(remotePathArgument);
        command.Add(localPathArgument);
        command.SetAction(Run(async (parseResult, cancellationToken) =>
        {
            var remotePath = parseResult.GetRequiredValue(remotePathArgument);
            var localPath = parseResult.GetValue(localPathArgument);
            if (string.IsNullOrWhiteSpace(localPath))
            {
                localPath = Path.GetFileName(remotePath.TrimEnd('/'));
            }

            if (string.IsNullOrWhiteSpace(localPath))
            {
                throw new CliException(
                    "Could not infer a local file name; specify the destination explicitly.");
            }

            var (api, _) = CreateAuthenticatedClient(parseResult, serverOption);
            using (api)
            {
                CliOutput.Info($"Downloading {remotePath} to {localPath}");

                var downloader = new VaultDownloader(new BlockTransferClient());
                var result = await downloader.DownloadAsync(
                    api,
                    remotePath,
                    localPath,
                    message => CliOutput.Info("  " + message),
                    cancellationToken);

                CliOutput.Success(
                    $"Saved {localPath} ({CliOutput.Bytes(result.Size)}, "
                    + $"{result.BlockCount} block(s)) in {result.Duration.TotalSeconds:0.#}s.");
                CliOutput.Info($"SHA-256 verified: {result.ContentHash}");
            }
        }));

        return command;
    }

    private static Command BuildDeleteCommand(Option<string> serverOption)
    {
        var pathArgument = new Argument<string>("path")
        {
            Description = "Vault path to delete.",
        };

        var command = new Command("delete", "Delete a file and its replicas.");
        command.Add(pathArgument);
        command.SetAction(Run(async (parseResult, cancellationToken) =>
        {
            var path = parseResult.GetRequiredValue(pathArgument);
            var (api, _) = CreateAuthenticatedClient(parseResult, serverOption);
            using (api)
            {
                var file = await api.GetFileByPathAsync(path, cancellationToken);
                await api.DeleteFileAsync(file.Id, cancellationToken);
                CliOutput.Success($"Deleted {file.Path}.");
            }
        }));

        return command;
    }

    private static Command BuildStatusCommand(Option<string> serverOption)
    {
        var command = new Command("status", "Show the signed-in account and cluster health.");
        command.SetAction(Run(async (parseResult, cancellationToken) =>
        {
            var (api, _) = CreateAuthenticatedClient(parseResult, serverOption);
            using (api)
            {
                var user = await api.GetCurrentUserAsync(cancellationToken);
                var cluster = await api.GetClusterStatusAsync(cancellationToken);

                CliOutput.Info($"Server:       {api.Server}");
                CliOutput.Info(
                    $"Signed in:    {user.Username}"
                    + (user.IsAdmin ? " (administrator)" : string.Empty));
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
        }));

        return command;
    }

    private static (VaultApiClient Api, Session Session) CreateAuthenticatedClient(
        ParseResult parseResult,
        Option<string> serverOption)
    {
        var store = new SessionStore();
        var session = store.Load()
            ?? throw new CliException("Not signed in. Run 'vault login' first.");

        if (session.ExpiresAt <= DateTimeOffset.UtcNow)
        {
            throw new CliException("The saved session has expired. Run 'vault login' again.");
        }

        var server = ResolveServer(parseResult.GetValue(serverOption), session.Server);
        return (new VaultApiClient(server, session.AccessToken), session);
    }

    private static string ResolveServer(string? explicitServer, string? savedServer)
    {
        var server = explicitServer
            ?? Environment.GetEnvironmentVariable("MINIVAULT_COORDINATOR")
            ?? savedServer
            ?? DefaultServer;

        if (!Uri.TryCreate(server, UriKind.Absolute, out var uri)
            || (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps))
        {
            throw new CliException($"'{server}' is not a valid HTTP Coordinator URL.");
        }

        return server.TrimEnd('/');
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
            var created = child.CreatedAt.ToLocalTime().ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture);
            CliOutput.Info(
                $"  {type,-5} {child.Name.PadRight(nameWidth)} {size,10} {status,-10} {created}");
        }
    }

    private static Func<ParseResult, CancellationToken, Task<int>> Run(
        Func<ParseResult, CancellationToken, Task> action) =>
        async (parseResult, cancellationToken) =>
        {
            try
            {
                await action(parseResult, cancellationToken);
                return 0;
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                CliOutput.Warn("Cancelled.");
                return 130;
            }
            catch (VaultApiException exception)
            {
                CliOutput.Error(exception.Message);
                return 1;
            }
            catch (CliException exception)
            {
                CliOutput.Error(exception.Message);
                return 1;
            }
            catch (HttpRequestException exception)
            {
                CliOutput.Error($"Could not reach the Coordinator: {exception.Message}");
                return 1;
            }
            catch (ProtocolException exception)
            {
                CliOutput.Error($"Storage transfer failed: {exception.Message}");
                return 1;
            }
            catch (IOException exception)
            {
                CliOutput.Error(exception.Message);
                return 1;
            }
        };
}
