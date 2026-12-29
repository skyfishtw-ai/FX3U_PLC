using System.Text.Json;

namespace Fx3uPlcMonitor.Api;

/// <summary>
/// Ollama 本地 RESTful API 專用用戶端（預設 <c>http://127.0.0.1:11434</c>）。
/// 封裝：
/// <list type="bullet">
///   <item><description><c>GET /api/tags</c> — 取得本機已下載模型清單</description></item>
///   <item><description><c>POST /api/generate</c> — 單輪文字生成（預設 <c>stream: false</c>）</description></item>
///   <item><description><c>POST /api/chat</c> — 多輪角色對話（支援 <c>system</c> / <c>user</c> / <c>assistant</c>）</description></item>
/// </list>
/// </summary>
public sealed class OllamaApiClient : IDisposable
{
    public const string DefaultBaseUrl = "http://127.0.0.1:11434";
    public const string DefaultModel = "gemma4:e4b";
    public const string DefaultGeneratePrompt = "一句話介紹五股";
    public const string DefaultSystemPrompt = "你是精簡、專業的繁體中文助理，專長為台灣地區資訊與三菱 FX3U PLC 機台監控診斷。";
    public const string DefaultUserPrompt = "一句話介紹五股";

    public const string TagsEndpoint = "/api/tags";
    public const string GenerateEndpoint = "/api/generate";
    public const string ChatEndpoint = "/api/chat";

    private readonly bool _ownsRestClient;

    public OllamaApiClient(string baseUrl = DefaultBaseUrl, HttpClient? httpClient = null)
    {
        RestClient = new RestApiClient(baseUrl, httpClient);
        _ownsRestClient = true;
    }

    public OllamaApiClient(RestApiClient restClient)
    {
        ArgumentNullException.ThrowIfNull(restClient);
        RestClient = restClient;
        _ownsRestClient = false;
    }

    public RestApiClient RestClient { get; }

    public string BaseUrl
    {
        get => RestClient.BaseUrl;
        set => RestClient.BaseUrl = value;
    }

    /// <summary>
    /// <c>GET /api/tags</c>：查詢本機 Ollama 已安裝的模型清單。
    /// </summary>
    public async Task<OllamaApiResult<OllamaTagsResponse>> GetTagsAsync(
        int timeoutSeconds = 30,
        CancellationToken ct = default)
    {
        RestApiResponse raw = await RestClient
            .GetAsync(TagsEndpoint, timeoutSeconds: timeoutSeconds, ct: ct)
            .ConfigureAwait(false);

        return DeserializeResult<OllamaTagsResponse>(raw);
    }

    /// <summary>
    /// <c>POST /api/generate</c>：執行單輪文字生成。
    /// </summary>
    public Task<OllamaApiResult<OllamaGenerateResponse>> GenerateAsync(
        string model,
        string prompt,
        bool stream = false,
        string? system = null,
        int timeoutSeconds = 120,
        CancellationToken ct = default)
    {
        var req = new OllamaGenerateRequest
        {
            Model = string.IsNullOrWhiteSpace(model) ? DefaultModel : model.Trim(),
            Prompt = prompt ?? string.Empty,
            System = string.IsNullOrWhiteSpace(system) ? null : system,
            Stream = stream
        };

        return GenerateAsync(req, timeoutSeconds, ct);
    }

    /// <summary>
    /// <c>POST /api/generate</c>：使用完整請求物件執行單輪文字生成。
    /// </summary>
    public async Task<OllamaApiResult<OllamaGenerateResponse>> GenerateAsync(
        OllamaGenerateRequest request,
        int timeoutSeconds = 120,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        string json = JsonSerializer.Serialize(request, RestApiJsonOptions.Default);

        RestApiResponse raw = await RestClient
            .PostJsonAsync(GenerateEndpoint, json, timeoutSeconds: timeoutSeconds, ct: ct)
            .ConfigureAwait(false);

        return DeserializeResult<OllamaGenerateResponse>(raw);
    }

    /// <summary>
    /// <c>POST /api/chat</c>：使用訊息清單執行對話（例如 <c>[system, user]</c>）。
    /// </summary>
    public Task<OllamaApiResult<OllamaChatResponse>> ChatAsync(
        string model,
        IReadOnlyList<OllamaChatMessage> messages,
        bool stream = false,
        int timeoutSeconds = 120,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(messages);
        var req = new OllamaChatRequest
        {
            Model = string.IsNullOrWhiteSpace(model) ? DefaultModel : model.Trim(),
            Messages = [.. messages],
            Stream = stream
        };

        return ChatAsync(req, timeoutSeconds, ct);
    }

    /// <summary>
    /// <c>POST /api/chat</c>：使用完整請求物件執行對話。
    /// </summary>
    public async Task<OllamaApiResult<OllamaChatResponse>> ChatAsync(
        OllamaChatRequest request,
        int timeoutSeconds = 120,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        string json = JsonSerializer.Serialize(request, RestApiJsonOptions.Default);

        RestApiResponse raw = await RestClient
            .PostJsonAsync(ChatEndpoint, json, timeoutSeconds: timeoutSeconds, ct: ct)
            .ConfigureAwait(false);

        return DeserializeResult<OllamaChatResponse>(raw);
    }

    /// <summary>
    /// 建立預設 <c>POST /api/generate</c> JSON 範本。
    /// </summary>
    public static string CreateDefaultGenerateJson(string? model = null, string? prompt = null)
    {
        var req = new OllamaGenerateRequest
        {
            Model = string.IsNullOrWhiteSpace(model) ? DefaultModel : model.Trim(),
            Prompt = string.IsNullOrWhiteSpace(prompt) ? DefaultGeneratePrompt : prompt,
            Stream = false
        };
        return RestApiJsonOptions.SerializeIndented(req);
    }

    /// <summary>
    /// 建立預設 <c>POST /api/chat</c> JSON 範本（包含 system 與 user 兩則訊息）。
    /// </summary>
    public static string CreateDefaultChatJson(
        string? model = null,
        string? systemPrompt = null,
        string? userPrompt = null)
    {
        var req = new OllamaChatRequest
        {
            Model = string.IsNullOrWhiteSpace(model) ? DefaultModel : model.Trim(),
            Messages =
            [
                OllamaChatMessage.System(string.IsNullOrWhiteSpace(systemPrompt) ? DefaultSystemPrompt : systemPrompt),
                OllamaChatMessage.User(string.IsNullOrWhiteSpace(userPrompt) ? DefaultUserPrompt : userPrompt)
            ],
            Stream = false
        };
        return RestApiJsonOptions.SerializeIndented(req);
    }

    /// <summary>
    /// 依據回應內容與端點路徑產生適合顯示給操作者的摘要文字。
    /// </summary>
    public static string BuildReadableSummary(RestApiResponse response)
    {
        if (!response.IsSuccess)
        {
            return response.ErrorMessage ?? $"請求失敗 (HTTP {response.StatusCode})";
        }

        if (string.IsNullOrWhiteSpace(response.ResponseBody))
        {
            return response.Method.Equals("HEAD", StringComparison.OrdinalIgnoreCase)
                ? $"HEAD 成功 (HTTP {response.StatusCode})"
                : "(空回應內容)";
        }

        string path = Uri.TryCreate(response.RequestUrl, UriKind.Absolute, out Uri? uri)
            ? uri.AbsolutePath
            : response.RequestUrl;

        try
        {
            if (path.EndsWith(TagsEndpoint, StringComparison.OrdinalIgnoreCase))
            {
                OllamaTagsResponse? tags = JsonSerializer.Deserialize<OllamaTagsResponse>(
                    response.ResponseBody,
                    RestApiJsonOptions.Default);
                if (tags?.Models is not null)
                {
                    if (tags.Models.Count == 0)
                    {
                        return "已連線至 Ollama，但目前沒有已下載的模型。";
                    }

                    var lines = new List<string> { $"共找到 {tags.Models.Count} 個模型：" };
                    foreach (OllamaModelInfo m in tags.Models)
                    {
                        double sizeGb = m.Size / (1024d * 1024d * 1024d);
                        string param = m.Details?.ParameterSize ?? "-";
                        string quant = m.Details?.QuantizationLevel ?? "-";
                        lines.Add($"• {m.Name}  ({sizeGb:0.00} GB, 參數: {param}, 量化: {quant})");
                    }

                    return string.Join(Environment.NewLine, lines);
                }
            }
            else if (path.EndsWith(GenerateEndpoint, StringComparison.OrdinalIgnoreCase))
            {
                OllamaGenerateResponse? gen = JsonSerializer.Deserialize<OllamaGenerateResponse>(
                    response.ResponseBody,
                    RestApiJsonOptions.Default);
                if (gen?.Response is not null)
                {
                    return $"{gen.Response.Trim()}{FormatMetricsSuffix(gen.Model, gen.TotalDuration, gen.EvalCount, gen.EvalDuration)}";
                }
            }
            else if (path.EndsWith(ChatEndpoint, StringComparison.OrdinalIgnoreCase))
            {
                OllamaChatResponse? chat = JsonSerializer.Deserialize<OllamaChatResponse>(
                    response.ResponseBody,
                    RestApiJsonOptions.Default);
                if (chat?.Message?.Content is not null)
                {
                    return $"{chat.Message.Content.Trim()}{FormatMetricsSuffix(chat.Model, chat.TotalDuration, chat.EvalCount, chat.EvalDuration)}";
                }
            }
        }
        catch (JsonException)
        {
            // 非預期 JSON 格式（例如 stream: true 回傳 NDJSON）時直接顯示原始內容
        }

        return response.FormattedBody;
    }

    private static string FormatMetricsSuffix(string? model, long? totalDurationNs, int? evalCount, long? evalDurationNs)
    {
        var parts = new List<string>();
        if (!string.IsNullOrWhiteSpace(model))
        {
            parts.Add($"模型: {model}");
        }

        if (totalDurationNs is > 0)
        {
            parts.Add($"總耗時: {totalDurationNs.Value / 1_000_000_000d:0.00} s");
        }

        if (evalCount is > 0 && evalDurationNs is > 0)
        {
            double tokPerSec = evalCount.Value / (evalDurationNs.Value / 1_000_000_000d);
            parts.Add($"輸出: {evalCount.Value} tokens ({tokPerSec:0.0} tok/s)");
        }

        return parts.Count == 0
            ? string.Empty
            : $"{Environment.NewLine}{Environment.NewLine}---{Environment.NewLine}{string.Join(" ｜ ", parts)}";
    }

    private static OllamaApiResult<T> DeserializeResult<T>(RestApiResponse raw) where T : class
    {
        if (!raw.IsSuccess || string.IsNullOrWhiteSpace(raw.ResponseBody))
        {
            return new OllamaApiResult<T> { RawResponse = raw };
        }

        try
        {
            T? data = JsonSerializer.Deserialize<T>(raw.ResponseBody, RestApiJsonOptions.Default);
            return new OllamaApiResult<T>
            {
                RawResponse = raw,
                Data = data
            };
        }
        catch (JsonException ex)
        {
            return new OllamaApiResult<T>
            {
                RawResponse = raw,
                ParseError = $"JSON 解析失敗：{ex.Message}"
            };
        }
    }

    public void Dispose()
    {
        if (_ownsRestClient)
        {
            RestClient.Dispose();
        }
    }
}
