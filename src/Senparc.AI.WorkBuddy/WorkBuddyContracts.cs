using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Senparc.AI.WorkBuddy;

public enum WorkBuddyTransport
{
    LocalHttpApi = 0,
    AcpHttp = 1,
    AcpStdio = 2,
    CloudOpenApi = 3,
    A2A = 4
}

public enum WorkBuddyRunStatus
{
    Unknown = 0,
    Queued = 1,
    Running = 2,
    Waiting = 3,
    Completed = 4,
    Failed = 5,
    Cancelled = 6
}

public sealed class WorkBuddyClientOptions
{
    public string BaseAddress { get; set; } = "http://127.0.0.1:8080";
    public WorkBuddyTransport Transport { get; set; } = WorkBuddyTransport.LocalHttpApi;
    public string? BearerToken { get; set; }
    public TimeSpan Timeout { get; set; } = TimeSpan.FromSeconds(60);
    public string ApiPrefix { get; set; } = "/api/v1";
}

public sealed class WorkBuddyRunRequest
{
    public required string Prompt { get; init; }
    public string? SessionId { get; init; }
    public string? WorkingDirectory { get; init; }
    public IReadOnlyDictionary<string, string>? Environment { get; init; }
}

public sealed class WorkBuddyRunInfo
{
    public string Id { get; init; } = string.Empty;
    public WorkBuddyRunStatus Status { get; init; } = WorkBuddyRunStatus.Unknown;
    public string? SessionId { get; init; }
    public string? Output { get; init; }
    public string? Error { get; init; }
    public DateTimeOffset? CreatedAt { get; init; }
    public DateTimeOffset? CompletedAt { get; init; }
    public JsonElement? Raw { get; init; }
}

public sealed class WorkBuddyRunEvent
{
    public required string RunId { get; init; }
    public string? EventId { get; init; }
    public string EventType { get; init; } = "message";
    public WorkBuddyRunStatus Status { get; init; } = WorkBuddyRunStatus.Unknown;
    public string? Text { get; init; }
    public string? Error { get; init; }
    public string? DataJson { get; init; }
    public bool IsTerminal { get; init; }
}

public sealed class WorkBuddySessionInfo
{
    public string Id { get; init; } = string.Empty;
    public string? Name { get; init; }
    public string? Status { get; init; }
    public DateTimeOffset? UpdatedAt { get; init; }
    public JsonElement? Raw { get; init; }
}

public sealed class WorkBuddyCapabilities
{
    public bool SupportsRuns { get; init; }
    public bool SupportsRunStream { get; init; }
    public bool SupportsCancellation { get; init; }
    public bool SupportsSessions { get; init; }
    public IReadOnlyList<string> RawCapabilities { get; init; } = [];
}

public interface IWorkBuddyClient : IDisposable
{
    Task<WorkBuddyCapabilities> GetCapabilitiesAsync(CancellationToken cancellationToken = default);
    Task<IReadOnlyList<WorkBuddySessionInfo>> ListSessionsAsync(CancellationToken cancellationToken = default);
    Task<WorkBuddyRunInfo> StartRunAsync(WorkBuddyRunRequest request, CancellationToken cancellationToken = default);
    Task<WorkBuddyRunInfo> GetRunAsync(string runId, CancellationToken cancellationToken = default);
    IAsyncEnumerable<WorkBuddyRunEvent> StreamRunAsync(string runId, CancellationToken cancellationToken = default);
    Task<bool> CancelRunAsync(string runId, CancellationToken cancellationToken = default);
}

public static class WorkBuddyClientFactory
{
    public const string RequestHeaderName = "X-CodeBuddy-Request";
    public const string RequestHeaderValue = "1";

    public static IWorkBuddyClient Create(
        WorkBuddyClientOptions options,
        HttpMessageHandler? handler = null)
    {
        ArgumentNullException.ThrowIfNull(options);
        if (options.Transport != WorkBuddyTransport.LocalHttpApi)
        {
            throw new NotSupportedException(
                $"The current client implements only {WorkBuddyTransport.LocalHttpApi}.");
        }

        var client = handler == null ? new HttpClient() : new HttpClient(handler);
        ConfigureClient(client, options);

        return new WorkBuddyHttpClient(client, options.ApiPrefix, ownsClient: true);
    }

    public static IWorkBuddyClient Create(
        WorkBuddyClientOptions options,
        HttpClient httpClient)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(httpClient);
        if (options.Transport != WorkBuddyTransport.LocalHttpApi)
        {
            throw new NotSupportedException(
                $"The current client implements only {WorkBuddyTransport.LocalHttpApi}.");
        }

        ConfigureClient(httpClient, options);
        return new WorkBuddyHttpClient(httpClient, options.ApiPrefix);
    }

    private static Uri NormalizeBaseAddress(string value)
    {
        if (!Uri.TryCreate(value, UriKind.Absolute, out var uri)
            || (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps)
            || string.IsNullOrWhiteSpace(uri.Host))
        {
            throw new ArgumentException("WorkBuddy BaseAddress must be an absolute HTTP or HTTPS URL.", nameof(value));
        }

        return uri;
    }

    private static void ConfigureClient(HttpClient client, WorkBuddyClientOptions options)
    {
        client.BaseAddress = NormalizeBaseAddress(options.BaseAddress);
        client.Timeout = options.Timeout;
        if (!client.DefaultRequestHeaders.Contains(RequestHeaderName))
        {
            client.DefaultRequestHeaders.TryAddWithoutValidation(RequestHeaderName, RequestHeaderValue);
        }
        client.DefaultRequestHeaders.Authorization =
            string.IsNullOrWhiteSpace(options.BearerToken)
                ? null
                : new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", options.BearerToken);
    }
}

public sealed class WorkBuddyHttpClient : IWorkBuddyClient, IDisposable
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        PropertyNameCaseInsensitive = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
    };

    private readonly HttpClient _httpClient;
    private readonly string _apiPrefix;
    private readonly bool _ownsClient;

    public WorkBuddyHttpClient(HttpClient httpClient, string apiPrefix = "/api/v1", bool ownsClient = false)
    {
        _httpClient = httpClient ?? throw new ArgumentNullException(nameof(httpClient));
        _apiPrefix = string.IsNullOrWhiteSpace(apiPrefix) ? "/api/v1" : "/" + apiPrefix.Trim('/');
        _ownsClient = ownsClient;
        if (!_httpClient.DefaultRequestHeaders.Contains(WorkBuddyClientFactory.RequestHeaderName))
        {
            _httpClient.DefaultRequestHeaders.TryAddWithoutValidation(
                WorkBuddyClientFactory.RequestHeaderName,
                WorkBuddyClientFactory.RequestHeaderValue);
        }
    }

    public async Task<WorkBuddyCapabilities> GetCapabilitiesAsync(CancellationToken cancellationToken = default)
    {
        using var response = await _httpClient.GetAsync(
            Path("capabilities"), HttpCompletionOption.ResponseHeadersRead, cancellationToken).ConfigureAwait(false);
        if (response.StatusCode == HttpStatusCode.NotFound)
        {
            _ = await ListSessionsAsync(cancellationToken).ConfigureAwait(false);
            return new WorkBuddyCapabilities
            {
                SupportsRuns = true,
                SupportsRunStream = true,
                SupportsCancellation = true,
                SupportsSessions = true,
                RawCapabilities = ["runs", "runs.stream", "runs.cancel", "sessions"]
            };
        }

        await EnsureSuccessAsync(response).ConfigureAwait(false);
        using var document = await JsonDocument.ParseAsync(
            await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false),
            cancellationToken: cancellationToken).ConfigureAwait(false);
        var values = Array(UnwrapData(document.RootElement), "capabilities", "features", "tools");
        var set = values.ToHashSet(StringComparer.OrdinalIgnoreCase);
        return new WorkBuddyCapabilities
        {
            SupportsRuns = set.Count == 0 || Any(set, "runs", "run"),
            SupportsRunStream = set.Count == 0 || Any(set, "runs.stream", "stream", "sse"),
            SupportsCancellation = set.Count == 0 || Any(set, "runs.cancel", "cancel"),
            SupportsSessions = set.Count == 0 || Any(set, "sessions", "session"),
            RawCapabilities = values
        };
    }

    public async Task<IReadOnlyList<WorkBuddySessionInfo>> ListSessionsAsync(CancellationToken cancellationToken = default)
    {
        using var response = await _httpClient.GetAsync(
            Path("sessions"), HttpCompletionOption.ResponseHeadersRead, cancellationToken).ConfigureAwait(false);
        await EnsureSuccessAsync(response).ConfigureAwait(false);
        using var document = await JsonDocument.ParseAsync(
            await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false),
            cancellationToken: cancellationToken).ConfigureAwait(false);
        var root = UnwrapData(document.RootElement);
        var array = root.ValueKind == JsonValueKind.Array ? root : Property(root, "sessions", "items", "data");
        return array.ValueKind == JsonValueKind.Array
            ? array.EnumerateArray().Select(MapSession).ToArray()
            : [];
    }

    public async Task<WorkBuddyRunInfo> StartRunAsync(
        WorkBuddyRunRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (string.IsNullOrWhiteSpace(request.Prompt))
        {
            throw new ArgumentException("WorkBuddy prompt is required.", nameof(request));
        }

        var messageId = Guid.NewGuid().ToString("N");
        var conversationId = string.IsNullOrWhiteSpace(request.SessionId)
            ? messageId
            : request.SessionId.Trim();

        using var response = await _httpClient.PostAsJsonAsync(
            Path("runs"),
            new
            {
                id = messageId,
                type = "message",
                version = "1.0",
                source = new
                {
                    platform = "generic",
                    sender = new
                    {
                        id = "ncf",
                        name = "NCF WorkBuddy Connector"
                    },
                    conversation = new
                    {
                        id = conversationId,
                        type = "direct"
                    }
                },
                payload = new
                {
                    text = request.Prompt,
                    cwd = request.WorkingDirectory,
                    environment = request.Environment
                }
            },
            JsonOptions,
            cancellationToken).ConfigureAwait(false);
        await EnsureSuccessAsync(response).ConfigureAwait(false);
        using var document = await JsonDocument.ParseAsync(
            await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false),
            cancellationToken: cancellationToken).ConfigureAwait(false);
        return MapRun(document.RootElement);
    }

    public async Task<WorkBuddyRunInfo> GetRunAsync(string runId, CancellationToken cancellationToken = default)
    {
        var id = RequireId(runId);
        using var response = await _httpClient.GetAsync(
            Path($"runs/{Uri.EscapeDataString(id)}"),
            HttpCompletionOption.ResponseHeadersRead,
            cancellationToken).ConfigureAwait(false);
        await EnsureSuccessAsync(response).ConfigureAwait(false);
        using var document = await JsonDocument.ParseAsync(
            await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false),
            cancellationToken: cancellationToken).ConfigureAwait(false);
        return MapRun(document.RootElement);
    }

    public async IAsyncEnumerable<WorkBuddyRunEvent> StreamRunAsync(
        string runId,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        var id = RequireId(runId);
        using var request = new HttpRequestMessage(HttpMethod.Get, Path($"runs/{Uri.EscapeDataString(id)}/stream"));
        request.Headers.Accept.ParseAdd("text/event-stream");
        using var response = await _httpClient.SendAsync(
            request, HttpCompletionOption.ResponseHeadersRead, cancellationToken).ConfigureAwait(false);
        await EnsureSuccessAsync(response).ConfigureAwait(false);
        await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
        using var reader = new StreamReader(stream);
        var eventName = "message";
        var eventId = string.Empty;
        var data = new StringBuilder();

        while (!reader.EndOfStream)
        {
            var line = await reader.ReadLineAsync(cancellationToken).ConfigureAwait(false);
            if (line == null)
            {
                break;
            }

            if (line.Length == 0)
            {
                if (data.Length > 0)
                {
                    yield return MapEvent(id, eventName, eventId, data.ToString());
                }

                eventName = "message";
                eventId = string.Empty;
                data.Clear();
                continue;
            }

            if (line.StartsWith(":", StringComparison.Ordinal))
            {
                continue;
            }

            var separator = line.IndexOf(':');
            var field = separator < 0 ? line : line[..separator];
            var value = separator < 0 ? string.Empty : line[(separator + 1)..].TrimStart();
            if (field == "event")
            {
                eventName = value;
            }
            else if (field == "id")
            {
                eventId = value;
            }
            else if (field == "data")
            {
                if (data.Length > 0)
                {
                    data.Append('\n');
                }

                data.Append(value);
            }
        }

        if (data.Length > 0)
        {
            yield return MapEvent(id, eventName, eventId, data.ToString());
        }
    }

    public async Task<bool> CancelRunAsync(string runId, CancellationToken cancellationToken = default)
    {
        var id = RequireId(runId);
        using var response = await _httpClient.PostAsync(
            Path($"runs/{Uri.EscapeDataString(id)}/cancel"), content: null, cancellationToken).ConfigureAwait(false);
        if (response.StatusCode == HttpStatusCode.NotFound)
        {
            return false;
        }

        await EnsureSuccessAsync(response).ConfigureAwait(false);
        return true;
    }

    public void Dispose()
    {
        if (_ownsClient)
        {
            _httpClient.Dispose();
        }
    }

    private string Path(string value) => $"{_apiPrefix}/{value.TrimStart('/')}";

    private static string RequireId(string id)
        => string.IsNullOrWhiteSpace(id)
            ? throw new ArgumentException("WorkBuddy run ID is required.", nameof(id))
            : id.Trim();

    private static async Task EnsureSuccessAsync(HttpResponseMessage response)
    {
        if (response.IsSuccessStatusCode)
        {
            return;
        }

        var body = await response.Content.ReadAsStringAsync().ConfigureAwait(false);
        throw new HttpRequestException(
            $"WorkBuddy request failed with HTTP {(int)response.StatusCode}: " +
            $"{(string.IsNullOrWhiteSpace(body) ? response.ReasonPhrase : body)}",
            inner: null,
            statusCode: response.StatusCode);
    }

    private static WorkBuddySessionInfo MapSession(JsonElement item) => new()
    {
        Id = String(item, "id", "session_id", "sessionId") ?? string.Empty,
        Name = String(item, "name", "title"),
        Status = String(item, "status", "state"),
        UpdatedAt = Date(item, "updated_at", "updatedAt", "last_activity_at"),
        Raw = item.Clone()
    };

    private static WorkBuddyRunInfo MapRun(JsonElement item)
    {
        var data = UnwrapData(item);
        return new WorkBuddyRunInfo
        {
            Id = String(data, "id", "run_id", "runId", "task_id", "taskId") ?? string.Empty,
            Status = ParseStatus(String(data, "status", "state")),
            SessionId = String(data, "session_id", "sessionId"),
            Output = String(data, "output", "result", "content", "message"),
            Error = String(data, "error", "error_message", "errorMessage"),
            CreatedAt = Date(data, "created_at", "createdAt"),
            CompletedAt = Date(data, "completed_at", "completedAt", "finished_at"),
            Raw = data.Clone()
        };
    }

    private static JsonElement UnwrapData(JsonElement root)
    {
        var data = Property(root, "data");
        return data.ValueKind is JsonValueKind.Object or JsonValueKind.Array ? data : root;
    }

    private static WorkBuddyRunEvent MapEvent(string runId, string eventName, string eventId, string data)
    {
        if (string.Equals(data, "[DONE]", StringComparison.OrdinalIgnoreCase))
        {
            return new WorkBuddyRunEvent
            {
                RunId = runId,
                EventId = eventId,
                EventType = eventName,
                Status = WorkBuddyRunStatus.Completed,
                IsTerminal = true
            };
        }

        if (!TryParseJson(data, out var root))
        {
            var plainStatus = ParseStatus(eventName);
            return new WorkBuddyRunEvent
            {
                RunId = runId,
                EventId = eventId,
                EventType = eventName,
                Status = plainStatus,
                Text = data,
                IsTerminal = IsTerminal(plainStatus, eventName)
            };
        }

        var status = ParseStatus(String(root, "status", "state", "phase") ?? eventName);
        return new WorkBuddyRunEvent
        {
            RunId = runId,
            EventId = eventId,
            EventType = String(root, "type", "event", "event_type") ?? eventName,
            Status = status,
            Text = String(root, "text", "content", "delta", "output", "message"),
            Error = String(root, "error", "error_message", "errorMessage"),
            DataJson = root.GetRawText(),
            IsTerminal = IsTerminal(status, eventName)
        };
    }

    private static WorkBuddyRunStatus ParseStatus(string? value)
        => value?.Trim().ToLowerInvariant() switch
        {
            "queued" or "pending" or "created" or "accepted" => WorkBuddyRunStatus.Queued,
            "running" or "started" or "in_progress" or "in-progress" => WorkBuddyRunStatus.Running,
            "waiting" or "paused" or "awaiting_approval" => WorkBuddyRunStatus.Waiting,
            "completed" or "complete" or "finished" or "success" or "succeeded" => WorkBuddyRunStatus.Completed,
            "failed" or "error" => WorkBuddyRunStatus.Failed,
            "cancelled" or "canceled" => WorkBuddyRunStatus.Cancelled,
            _ => WorkBuddyRunStatus.Unknown
        };

    private static bool IsTerminal(WorkBuddyRunStatus status, string eventName)
        => status is WorkBuddyRunStatus.Completed or WorkBuddyRunStatus.Failed or WorkBuddyRunStatus.Cancelled
            || eventName.Contains("done", StringComparison.OrdinalIgnoreCase)
            || eventName.Contains("complete", StringComparison.OrdinalIgnoreCase)
            || eventName.Contains("finish", StringComparison.OrdinalIgnoreCase);

    private static bool TryParseJson(string value, out JsonElement root)
    {
        try
        {
            using var document = JsonDocument.Parse(value);
            root = document.RootElement.Clone();
            return true;
        }
        catch (JsonException)
        {
            root = default;
            return false;
        }
    }

    private static JsonElement Property(JsonElement root, params string[] names)
    {
        if (root.ValueKind != JsonValueKind.Object)
        {
            return default;
        }

        foreach (var property in root.EnumerateObject())
        {
            if (names.Any(name => string.Equals(property.Name, name, StringComparison.OrdinalIgnoreCase)))
            {
                return property.Value;
            }
        }

        return default;
    }

    private static string? String(JsonElement root, params string[] names)
    {
        if (root.ValueKind != JsonValueKind.Object)
        {
            return null;
        }

        foreach (var property in root.EnumerateObject())
        {
            if (names.Any(name => string.Equals(property.Name, name, StringComparison.OrdinalIgnoreCase)))
            {
                return property.Value.ValueKind == JsonValueKind.Null
                    ? null
                    : property.Value.ToString();
            }
        }

        return null;
    }

    private static DateTimeOffset? Date(JsonElement root, params string[] names)
        => DateTimeOffset.TryParse(
            String(root, names),
            CultureInfo.InvariantCulture,
            DateTimeStyles.AssumeUniversal,
            out var parsed)
            ? parsed
            : null;

    private static IReadOnlyList<string> Array(JsonElement root, params string[] names)
    {
        var value = Property(root, names);
        return value.ValueKind == JsonValueKind.Array
            ? value.EnumerateArray()
                .Select(item => item.ValueKind == JsonValueKind.String ? item.GetString() : item.ToString())
                .Where(item => !string.IsNullOrWhiteSpace(item))
                .Cast<string>()
                .ToArray()
            : [];
    }

    private static bool Any(HashSet<string> values, params string[] candidates)
        => candidates.Any(values.Contains);
}
