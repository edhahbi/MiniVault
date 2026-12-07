using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using MiniVault.Protocol.Contracts;

namespace MiniVault.TestSupport;

/// <summary>Thin HTTP client for the Coordinator control-plane API.</summary>
public sealed class VaultApiClient : IDisposable
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    private readonly HttpClient http;
    private readonly string server;
    private readonly string? accessToken;

    public VaultApiClient(string server, string? accessToken)
    {
        this.server = server.TrimEnd('/');
        this.accessToken = accessToken;
        http = new HttpClient
        {
            Timeout = TimeSpan.FromSeconds(60),
        };
    }

    public string Server => server;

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

    public Task<FileResponse> GetFileByPathAsync(
        string path,
        CancellationToken cancellationToken) =>
        SendAsync<FileResponse>(
            HttpMethod.Get,
            $"/api/files/by-path?path={Uri.EscapeDataString(path)}",
            null,
            cancellationToken);

    public Task<UploadPlanResponse> InitiateUploadAsync(
        UploadInitiateRequest request,
        CancellationToken cancellationToken) =>
        SendAsync<UploadPlanResponse>(
            HttpMethod.Post,
            "/api/files/upload/initiate",
            request,
            cancellationToken);

    public Task<FileResponse> CompleteUploadAsync(
        Guid uploadId,
        UploadCompleteRequest request,
        CancellationToken cancellationToken) =>
        SendAsync<FileResponse>(
            HttpMethod.Post,
            $"/api/files/upload/{uploadId:D}/complete",
            request,
            cancellationToken);

    public Task<DownloadPlanResponse> GetDownloadPlanAsync(
        Guid fileId,
        CancellationToken cancellationToken) =>
        SendAsync<DownloadPlanResponse>(
            HttpMethod.Get,
            $"/api/files/{fileId:D}/download-plan",
            null,
            cancellationToken);

    public Task<ClusterStatusResponse> GetClusterStatusAsync(CancellationToken cancellationToken) =>
        SendAsync<ClusterStatusResponse>(
            HttpMethod.Get,
            "/api/cluster/summary",
            null,
            cancellationToken);

    public Task<ClusterMetricsResponse> GetMetricsAsync(CancellationToken cancellationToken) =>
        SendAsync<ClusterMetricsResponse>(
            HttpMethod.Get,
            "/api/cluster/metrics",
            null,
            cancellationToken);

    public Task<IReadOnlyList<ClusterNodeResponse>> GetNodesAsync(CancellationToken cancellationToken) =>
        SendAsync<IReadOnlyList<ClusterNodeResponse>>(
            HttpMethod.Get,
            "/api/cluster/nodes",
            null,
            cancellationToken);

    public async Task<FileResponse> UploadAsync(
        string path,
        byte[] content,
        CancellationToken cancellationToken)
    {
        using var request = BuildRequest(
            HttpMethod.Put,
            $"/api/files/upload?path={Uri.EscapeDataString(path)}",
            null);
        request.Content = new ByteArrayContent(content);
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

    public async Task<byte[]> DownloadAsync(
        Guid fileId,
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

        return await response.Content.ReadAsByteArrayAsync(cancellationToken);
    }

    public async Task<byte[]> DownloadByPathAsync(
        string path,
        CancellationToken cancellationToken)
    {
        var file = await GetFileByPathAsync(path, cancellationToken);
        return await DownloadAsync(file.Id, cancellationToken);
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
        var request = new HttpRequestMessage(method, new Uri(server + path));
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
