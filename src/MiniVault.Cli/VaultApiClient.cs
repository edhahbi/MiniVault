using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using MiniVault.Protocol.Contracts;

namespace MiniVault.Cli;

/// <summary>HTTP client for the Coordinator control-plane API.</summary>
public sealed class VaultApiClient : IDisposable
{
    private const int CopyBufferSize = 64 * 1024;

    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    private readonly HttpClient http;
    private readonly string? accessToken;

    public VaultApiClient(string server, string? accessToken)
    {
        Server = server.TrimEnd('/');
        this.accessToken = accessToken;
        http = new HttpClient
        {
            // Large transfers rely on the caller's cancellation token, not a fixed timeout.
            Timeout = Timeout.InfiniteTimeSpan,
        };
    }

    public string Server { get; }

    public Task<AuthResponse> RegisterAsync(
        string username,
        string password,
        CancellationToken cancellationToken) =>
        SendAsync<AuthResponse>(
            HttpMethod.Post,
            "/api/auth/register",
            new RegisterRequest(username, password),
            cancellationToken);

    public Task<AuthResponse> LoginAsync(
        string username,
        string password,
        CancellationToken cancellationToken) =>
        SendAsync<AuthResponse>(
            HttpMethod.Post,
            "/api/auth/login",
            new LoginRequest(username, password),
            cancellationToken);

    public Task<UserInfoResponse> GetCurrentUserAsync(CancellationToken cancellationToken) =>
        SendAsync<UserInfoResponse>(HttpMethod.Get, "/api/auth/me", null, cancellationToken);

    public Task<DirectoryResponse> CreateDirectoryAsync(
        string path,
        CancellationToken cancellationToken) =>
        SendAsync<DirectoryResponse>(
            HttpMethod.Post,
            "/api/directories",
            new CreateDirectoryRequest(path, null, null),
            cancellationToken);

    public Task<DirectoryResponse> GetDirectoryByPathAsync(
        string path,
        CancellationToken cancellationToken) =>
        SendAsync<DirectoryResponse>(
            HttpMethod.Get,
            $"/api/directories/by-path?path={Uri.EscapeDataString(path)}",
            null,
            cancellationToken);

    public Task<DirectoryListingResponse> ListDirectoryAsync(
        Guid directoryId,
        CancellationToken cancellationToken) =>
        SendAsync<DirectoryListingResponse>(
            HttpMethod.Get,
            $"/api/directories/{directoryId:D}/children",
            null,
            cancellationToken);

    public async Task<DirectoryListingResponse> ListByPathAsync(
        string path,
        CancellationToken cancellationToken)
    {
        var directory = await GetDirectoryByPathAsync(path, cancellationToken);
        return await ListDirectoryAsync(directory.Id, cancellationToken);
    }

    public Task<FileResponse> GetFileByPathAsync(
        string path,
        CancellationToken cancellationToken) =>
        SendAsync<FileResponse>(
            HttpMethod.Get,
            $"/api/files/by-path?path={Uri.EscapeDataString(path)}",
            null,
            cancellationToken);

    public Task<ClusterStatusResponse> GetClusterStatusAsync(CancellationToken cancellationToken) =>
        SendAsync<ClusterStatusResponse>(
            HttpMethod.Get,
            "/api/cluster/summary",
            null,
            cancellationToken);

    public async Task<FileResponse> UploadAsync(
        string path,
        Stream content,
        long length,
        Action<long>? progress,
        CancellationToken cancellationToken)
    {
        using var request = BuildRequest(
            HttpMethod.Put,
            $"/api/files/upload?path={Uri.EscapeDataString(path)}",
            body: null);
        request.Content = new ProgressStreamContent(content, length, progress);
        request.Content.Headers.ContentType = new MediaTypeHeaderValue("application/octet-stream");

        using var response = await http.SendAsync(
            request,
            HttpCompletionOption.ResponseHeadersRead,
            cancellationToken);

        if (!response.IsSuccessStatusCode)
        {
            throw await CreateExceptionAsync(response, cancellationToken);
        }

        var result = await response.Content.ReadFromJsonAsync<FileResponse>(
            JsonOptions,
            cancellationToken);
        return result ?? throw new VaultApiException(
            "The Coordinator returned an empty response.",
            response.StatusCode);
    }

    public async Task DownloadAsync(
        Guid fileId,
        Stream destination,
        Action<long, long>? progress,
        CancellationToken cancellationToken)
    {
        using var request = BuildRequest(HttpMethod.Get, $"/api/files/{fileId:D}/content", null);
        using var response = await http.SendAsync(
            request,
            HttpCompletionOption.ResponseHeadersRead,
            cancellationToken);

        if (!response.IsSuccessStatusCode)
        {
            throw await CreateExceptionAsync(response, cancellationToken);
        }

        var total = response.Content.Headers.ContentLength ?? 0;
        await using var source = await response.Content.ReadAsStreamAsync(cancellationToken);
        var buffer = new byte[CopyBufferSize];
        var done = 0L;
        int read;

        while ((read = await source.ReadAsync(buffer, cancellationToken)) > 0)
        {
            await destination.WriteAsync(buffer.AsMemory(0, read), cancellationToken);
            done += read;
            progress?.Invoke(done, total);
        }
    }

    public async Task DeleteFileAsync(Guid fileId, CancellationToken cancellationToken)
    {
        using var request = BuildRequest(HttpMethod.Delete, $"/api/files/{fileId:D}", null);
        using var response = await http.SendAsync(
            request,
            HttpCompletionOption.ResponseHeadersRead,
            cancellationToken);

        if (!response.IsSuccessStatusCode)
        {
            throw await CreateExceptionAsync(response, cancellationToken);
        }
    }

    public void Dispose() => http.Dispose();

    private async Task<T> SendAsync<T>(
        HttpMethod method,
        string path,
        object? body,
        CancellationToken cancellationToken)
    {
        using var request = BuildRequest(method, path, body);
        using var response = await http.SendAsync(
            request,
            HttpCompletionOption.ResponseHeadersRead,
            cancellationToken);

        if (!response.IsSuccessStatusCode)
        {
            throw await CreateExceptionAsync(response, cancellationToken);
        }

        var result = await response.Content.ReadFromJsonAsync<T>(JsonOptions, cancellationToken);
        return result ?? throw new VaultApiException(
            "The Coordinator returned an empty response.",
            response.StatusCode);
    }

    private HttpRequestMessage BuildRequest(HttpMethod method, string path, object? body)
    {
        var request = new HttpRequestMessage(method, new Uri(Server + path));
        if (!string.IsNullOrWhiteSpace(accessToken))
        {
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
        }

        if (body is not null)
        {
            request.Content = JsonContent.Create(body, body.GetType(), options: JsonOptions);
        }

        return request;
    }

    private static async Task<VaultApiException> CreateExceptionAsync(
        HttpResponseMessage response,
        CancellationToken cancellationToken)
    {
        var raw = string.Empty;
        string? detail = null;
        string? code = null;

        try
        {
            raw = await response.Content.ReadAsStringAsync(cancellationToken);
            if (!string.IsNullOrWhiteSpace(raw))
            {
                using var document = JsonDocument.Parse(raw);
                if (document.RootElement.ValueKind == JsonValueKind.Object)
                {
                    detail = ReadString(document.RootElement, "detail")
                        ?? ReadString(document.RootElement, "title");
                    code = ReadString(document.RootElement, "code");
                }
            }
        }
        catch (JsonException)
        {
            // Not a ProblemDetails body; fall back to the raw response.
        }

        if (string.IsNullOrWhiteSpace(detail))
        {
            detail = string.IsNullOrWhiteSpace(raw)
                ? $"The Coordinator returned {(int)response.StatusCode} {response.ReasonPhrase}."
                : raw.Trim();
        }

        if (detail.Length > 2000)
        {
            detail = detail[..2000];
        }

        return new VaultApiException(detail, response.StatusCode, code);
    }

    private static string? ReadString(JsonElement element, string propertyName) =>
        element.TryGetProperty(propertyName, out var value) && value.ValueKind == JsonValueKind.String
            ? value.GetString()
            : null;
}

/// <summary>A Coordinator error response carrying the HTTP status and stable error code.</summary>
public sealed class VaultApiException(
    string message,
    HttpStatusCode statusCode,
    string? code = null) : Exception(message)
{
    public HttpStatusCode StatusCode { get; } = statusCode;

    public string? Code { get; } = code;
}

/// <summary>Streams a request body while reporting how many bytes have been sent.</summary>
internal sealed class ProgressStreamContent(
    Stream source,
    long length,
    Action<long>? progress) : HttpContent
{
    private const int BufferSize = 64 * 1024;

    protected override Task SerializeToStreamAsync(Stream stream, TransportContext? context) =>
        SerializeToStreamAsync(stream, context, CancellationToken.None);

    protected override async Task SerializeToStreamAsync(
        Stream stream,
        TransportContext? context,
        CancellationToken cancellationToken)
    {
        var buffer = new byte[BufferSize];
        var transferred = 0L;
        int read;

        while ((read = await source.ReadAsync(buffer, cancellationToken)) > 0)
        {
            await stream.WriteAsync(buffer.AsMemory(0, read), cancellationToken);
            transferred += read;
            progress?.Invoke(transferred);
        }
    }

    protected override bool TryComputeLength(out long contentLength)
    {
        contentLength = length;
        return true;
    }
}
