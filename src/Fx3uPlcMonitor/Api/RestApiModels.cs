using System.Text.Json;
using System.Text.Json.Serialization;

namespace Fx3uPlcMonitor.Api;

/// <summary>
/// RESTful API 與 Ollama 通訊共用 JSON 序列化設定與格式化工具。
/// </summary>
public static class RestApiJsonOptions
{
    public static JsonSerializerOptions Default { get; } = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
        PropertyNameCaseInsensitive = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
    };

    public static JsonSerializerOptions Indented { get; } = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
        PropertyNameCaseInsensitive = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        WriteIndented = true,
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };

    /// <summary>
    /// 嘗試將 JSON 字串美化排版；若非有效 JSON 則回傳原字串。
    /// </summary>
    public static string TryFormatJson(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return string.Empty;
        }

        try
        {
            using JsonDocument doc = JsonDocument.Parse(raw);
            return JsonSerializer.Serialize(doc.RootElement, Indented);
        }
        catch (JsonException)
        {
            return raw;
        }
    }

    public static string SerializeIndented<T>(T value)
        => JsonSerializer.Serialize(value, Indented);
}

/// <summary>
/// 支援的標準 HTTP 方法清單。
/// </summary>
public static class RestHttpMethods
{
    public static readonly IReadOnlyList<string> All =
    [
        "GET",
        "POST",
        "PUT",
        "PATCH",
        "DELETE",
        "HEAD"
    ];

    public static bool AllowsRequestBody(string method)
    {
        return !method.Equals("GET", StringComparison.OrdinalIgnoreCase) &&
               !method.Equals("HEAD", StringComparison.OrdinalIgnoreCase);
    }
}

/// <summary>
/// 通用 RESTful HTTP 請求描述。
/// </summary>
public sealed record RestApiRequest
{
    public string Method { get; init; } = "GET";
    public string Url { get; init; } = string.Empty;
    public IReadOnlyDictionary<string, string>? Headers { get; init; }
    public string? Body { get; init; }
    public string ContentType { get; init; } = "application/json";
    public int TimeoutSeconds { get; init; } = 120;
}

/// <summary>
/// 通用 RESTful HTTP 回應結果。
/// </summary>
public sealed record RestApiResponse
{
    public bool IsSuccess { get; init; }
    public int StatusCode { get; init; }
    public string ReasonPhrase { get; init; } = string.Empty;
    public string Method { get; init; } = string.Empty;
    public string RequestUrl { get; init; } = string.Empty;
    public string ResponseBody { get; init; } = string.Empty;
    public string FormattedBody { get; init; } = string.Empty;
    public IReadOnlyDictionary<string, string> Headers { get; init; } = new Dictionary<string, string>();
    public double ElapsedMs { get; init; }
    public string? ErrorMessage { get; init; }
    public long TimestampUtcMs { get; init; } = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
    public bool WasCancelled { get; init; }
}

/// <summary>
/// RESTful API 請求歷史紀錄項目。
/// </summary>
public sealed record RestApiLogEntry
{
    public DateTime Timestamp { get; init; } = DateTime.Now;
    public string Method { get; init; } = string.Empty;
    public string Url { get; init; } = string.Empty;
    public int StatusCode { get; init; }
    public double ElapsedMs { get; init; }
    public bool IsSuccess { get; init; }
    public string Summary { get; init; } = string.Empty;

    public string FormatLine()
    {
        string statusText = StatusCode > 0 ? StatusCode.ToString() : "ERR";
        string suffix = string.IsNullOrWhiteSpace(Summary) ? string.Empty : $" | {Summary}";
        return $"[{Timestamp:HH:mm:ss.fff}] {Method,-6} {Url} -> {statusText} ({ElapsedMs:0.#} ms){suffix}";
    }
}

/// <summary>
/// Ollama <c>GET /api/tags</c> 回應模型。
/// </summary>
public sealed record OllamaTagsResponse
{
    public List<OllamaModelInfo> Models { get; init; } = [];
}

public sealed record OllamaModelInfo
{
    public string Name { get; init; } = string.Empty;
    public string? Model { get; init; }
    public string? ModifiedAt { get; init; }
    public long Size { get; init; }
    public string? Digest { get; init; }
    public OllamaModelDetails? Details { get; init; }
}

public sealed record OllamaModelDetails
{
    public string? ParentModel { get; init; }
    public string? Format { get; init; }
    public string? Family { get; init; }
    public string? ParameterSize { get; init; }
    public string? QuantizationLevel { get; init; }
}

/// <summary>
/// Ollama <c>POST /api/generate</c> 請求模型。
/// </summary>
public sealed record OllamaGenerateRequest
{
    public string Model { get; init; } = OllamaApiClient.DefaultModel;
    public string Prompt { get; init; } = string.Empty;
    public string? System { get; init; }
    public bool Stream { get; init; }
    public Dictionary<string, object>? Options { get; init; }
}

/// <summary>
/// Ollama <c>POST /api/generate</c> 回應模型。
/// </summary>
public sealed record OllamaGenerateResponse
{
    public string? Model { get; init; }
    public string? CreatedAt { get; init; }
    public string? Response { get; init; }
    public bool Done { get; init; }
    public string? DoneReason { get; init; }
    public long? TotalDuration { get; init; }
    public long? LoadDuration { get; init; }
    public int? PromptEvalCount { get; init; }
    public long? PromptEvalDuration { get; init; }
    public int? EvalCount { get; init; }
    public long? EvalDuration { get; init; }
}

/// <summary>
/// Ollama 對話訊息項目（role: system / user / assistant）。
/// </summary>
public sealed record OllamaChatMessage
{
    public string Role { get; init; } = "user";
    public string Content { get; init; } = string.Empty;

    public static OllamaChatMessage System(string content) => new() { Role = "system", Content = content };
    public static OllamaChatMessage User(string content) => new() { Role = "user", Content = content };
    public static OllamaChatMessage Assistant(string content) => new() { Role = "assistant", Content = content };
}

/// <summary>
/// Ollama <c>POST /api/chat</c> 請求模型。
/// </summary>
public sealed record OllamaChatRequest
{
    public string Model { get; init; } = OllamaApiClient.DefaultModel;
    public List<OllamaChatMessage> Messages { get; init; } = [];
    public bool Stream { get; init; }
    public Dictionary<string, object>? Options { get; init; }
}

/// <summary>
/// Ollama <c>POST /api/chat</c> 回應模型。
/// </summary>
public sealed record OllamaChatResponse
{
    public string? Model { get; init; }
    public string? CreatedAt { get; init; }
    public OllamaChatMessage? Message { get; init; }
    public bool Done { get; init; }
    public string? DoneReason { get; init; }
    public long? TotalDuration { get; init; }
    public long? LoadDuration { get; init; }
    public int? PromptEvalCount { get; init; }
    public long? PromptEvalDuration { get; init; }
    public int? EvalCount { get; init; }
    public long? EvalDuration { get; init; }
}

/// <summary>
/// Ollama API 呼叫結果，同時保留原始 HTTP 回應與反序列化後的強型別資料。
/// </summary>
public sealed record OllamaApiResult<T>
{
    public required RestApiResponse RawResponse { get; init; }
    public T? Data { get; init; }
    public string? ParseError { get; init; }
    public bool IsSuccess => RawResponse.IsSuccess && Data is not null && string.IsNullOrEmpty(ParseError);
}
