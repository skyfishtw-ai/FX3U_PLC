using System.Diagnostics;
using System.Net.Http.Headers;
using System.Text;

namespace Fx3uPlcMonitor.Api;

/// <summary>
/// 通用 RESTful API 用戶端（支援 GET / POST / PUT / PATCH / DELETE / HEAD 及自訂標頭與 JSON 主體）。
/// </summary>
public sealed class RestApiClient : IDisposable
{
    private const int MaxHistoryEntries = 200;

    private readonly HttpClient _httpClient;
    private readonly bool _ownsHttpClient;
    private readonly Queue<RestApiLogEntry> _history = new();
    private readonly Lock _historyLock = new();
    private string _baseUrl = string.Empty;
    private bool _disposed;

    public RestApiClient(string? baseUrl = null, HttpClient? httpClient = null)
    {
        BaseUrl = baseUrl ?? string.Empty;
        if (httpClient is not null)
        {
            _httpClient = httpClient;
            _ownsHttpClient = false;
        }
        else
        {
            _httpClient = new HttpClient
            {
                Timeout = Timeout.InfiniteTimeSpan
            };
            _ownsHttpClient = true;
        }
    }

    /// <summary>
    /// 預設基礎網址（例如 <c>http://127.0.0.1:11434</c>）。當請求路徑為相對路徑時自動組合。
    /// </summary>
    public string BaseUrl
    {
        get => Volatile.Read(ref _baseUrl);
        set => Volatile.Write(ref _baseUrl, NormalizeBaseUrl(value));
    }

    /// <summary>
    /// 每次請求完成（成功或失敗）後觸發紀錄事件。
    /// </summary>
    public event Action<RestApiLogEntry>? RequestCompleted;

    /// <summary>
    /// 取得最近的請求紀錄快照。
    /// </summary>
    public IReadOnlyList<RestApiLogEntry> GetHistorySnapshot()
    {
        lock (_historyLock)
        {
            return _history.ToArray();
        }
    }

    public void ClearHistory()
    {
        lock (_historyLock)
        {
            _history.Clear();
        }
    }

    public Task<RestApiResponse> GetAsync(
        string url,
        IReadOnlyDictionary<string, string>? headers = null,
        int timeoutSeconds = 120,
        CancellationToken ct = default)
        => SendAsync(new RestApiRequest
        {
            Method = "GET",
            Url = url,
            Headers = headers,
            TimeoutSeconds = timeoutSeconds
        }, ct);

    public Task<RestApiResponse> PostJsonAsync(
        string url,
        string jsonBody,
        IReadOnlyDictionary<string, string>? headers = null,
        int timeoutSeconds = 120,
        CancellationToken ct = default)
        => SendAsync(new RestApiRequest
        {
            Method = "POST",
            Url = url,
            Headers = headers,
            Body = jsonBody,
            ContentType = "application/json",
            TimeoutSeconds = timeoutSeconds
        }, ct);

    public Task<RestApiResponse> PutJsonAsync(
        string url,
        string jsonBody,
        IReadOnlyDictionary<string, string>? headers = null,
        int timeoutSeconds = 120,
        CancellationToken ct = default)
        => SendAsync(new RestApiRequest
        {
            Method = "PUT",
            Url = url,
            Headers = headers,
            Body = jsonBody,
            ContentType = "application/json",
            TimeoutSeconds = timeoutSeconds
        }, ct);

    public Task<RestApiResponse> PatchJsonAsync(
        string url,
        string jsonBody,
        IReadOnlyDictionary<string, string>? headers = null,
        int timeoutSeconds = 120,
        CancellationToken ct = default)
        => SendAsync(new RestApiRequest
        {
            Method = "PATCH",
            Url = url,
            Headers = headers,
            Body = jsonBody,
            ContentType = "application/json",
            TimeoutSeconds = timeoutSeconds
        }, ct);

    public Task<RestApiResponse> DeleteAsync(
        string url,
        IReadOnlyDictionary<string, string>? headers = null,
        string? jsonBody = null,
        int timeoutSeconds = 120,
        CancellationToken ct = default)
        => SendAsync(new RestApiRequest
        {
            Method = "DELETE",
            Url = url,
            Headers = headers,
            Body = jsonBody,
            ContentType = "application/json",
            TimeoutSeconds = timeoutSeconds
        }, ct);

    /// <summary>
    /// 執行通用 HTTP 請求；所有網路、逾時與格式錯誤皆封裝在 <see cref="RestApiResponse"/> 回傳，不會拋出例外中斷 UI。
    /// </summary>
    public async Task<RestApiResponse> SendAsync(RestApiRequest request, CancellationToken ct = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentNullException.ThrowIfNull(request);

        string methodName = string.IsNullOrWhiteSpace(request.Method)
            ? "GET"
            : request.Method.Trim().ToUpperInvariant();

        if (!TryResolveUri(BaseUrl, request.Url, out Uri? targetUri, out string? uriError))
        {
            return RecordAndReturn(new RestApiResponse
            {
                IsSuccess = false,
                StatusCode = 0,
                ReasonPhrase = "Invalid URL",
                Method = methodName,
                RequestUrl = request.Url ?? string.Empty,
                ErrorMessage = uriError ?? "網址格式無效。"
            });
        }

        HttpMethod httpMethod;
        try
        {
            httpMethod = new HttpMethod(methodName);
        }
        catch (FormatException ex)
        {
            return RecordAndReturn(new RestApiResponse
            {
                IsSuccess = false,
                StatusCode = 0,
                ReasonPhrase = "Invalid Method",
                Method = methodName,
                RequestUrl = targetUri!.ToString(),
                ErrorMessage = $"不支援的 HTTP 方法 '{methodName}': {ex.Message}"
            });
        }

        using var message = new HttpRequestMessage(httpMethod, targetUri);
        string effectiveContentType = string.IsNullOrWhiteSpace(request.ContentType)
            ? "application/json"
            : request.ContentType.Trim();

        if (request.Headers is not null)
        {
            foreach (KeyValuePair<string, string> kvp in request.Headers)
            {
                string key = kvp.Key?.Trim() ?? string.Empty;
                if (string.IsNullOrEmpty(key))
                {
                    continue;
                }

                if (key.Equals("Content-Type", StringComparison.OrdinalIgnoreCase))
                {
                    effectiveContentType = StripCharsetParameter(kvp.Value);
                    continue;
                }

                message.Headers.TryAddWithoutValidation(key, kvp.Value);
            }
        }

        if (RestHttpMethods.AllowsRequestBody(methodName) && !string.IsNullOrEmpty(request.Body))
        {
            message.Content = new StringContent(request.Body, Encoding.UTF8, effectiveContentType);
        }

        int timeoutSeconds = Math.Clamp(request.TimeoutSeconds <= 0 ? 120 : request.TimeoutSeconds, 1, 3600);
        using var timeoutCts = new CancellationTokenSource(TimeSpan.FromSeconds(timeoutSeconds));
        using var linkedCts = CancellationTokenSource.CreateLinkedTokenSource(ct, timeoutCts.Token);

        var sw = Stopwatch.StartNew();
        try
        {
            using HttpResponseMessage httpResp = await _httpClient
                .SendAsync(message, HttpCompletionOption.ResponseContentRead, linkedCts.Token)
                .ConfigureAwait(false);

            string rawBody = httpMethod == HttpMethod.Head
                ? string.Empty
                : await httpResp.Content.ReadAsStringAsync(linkedCts.Token).ConfigureAwait(false);

            sw.Stop();

            var respHeaders = CollectResponseHeaders(httpResp);
            string formatted = RestApiJsonOptions.TryFormatJson(rawBody);

            return RecordAndReturn(new RestApiResponse
            {
                IsSuccess = httpResp.IsSuccessStatusCode,
                StatusCode = (int)httpResp.StatusCode,
                ReasonPhrase = httpResp.ReasonPhrase ?? string.Empty,
                Method = methodName,
                RequestUrl = targetUri!.ToString(),
                ResponseBody = rawBody,
                FormattedBody = formatted,
                Headers = respHeaders,
                ElapsedMs = Math.Round(sw.Elapsed.TotalMilliseconds, 1),
                ErrorMessage = httpResp.IsSuccessStatusCode
                    ? null
                    : $"HTTP {(int)httpResp.StatusCode} {httpResp.ReasonPhrase}".Trim()
            });
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            sw.Stop();
            return RecordAndReturn(new RestApiResponse
            {
                IsSuccess = false,
                StatusCode = 0,
                ReasonPhrase = "Cancelled",
                Method = methodName,
                RequestUrl = targetUri!.ToString(),
                ElapsedMs = Math.Round(sw.Elapsed.TotalMilliseconds, 1),
                WasCancelled = true,
                ErrorMessage = "請求已由使用者取消。"
            });
        }
        catch (OperationCanceledException)
        {
            sw.Stop();
            return RecordAndReturn(new RestApiResponse
            {
                IsSuccess = false,
                StatusCode = 0,
                ReasonPhrase = "Timeout",
                Method = methodName,
                RequestUrl = targetUri!.ToString(),
                ElapsedMs = Math.Round(sw.Elapsed.TotalMilliseconds, 1),
                ErrorMessage = $"請求逾時（超過 {timeoutSeconds} 秒）。"
            });
        }
        catch (HttpRequestException ex)
        {
            sw.Stop();
            return RecordAndReturn(new RestApiResponse
            {
                IsSuccess = false,
                StatusCode = 0,
                ReasonPhrase = "Connection Error",
                Method = methodName,
                RequestUrl = targetUri!.ToString(),
                ElapsedMs = Math.Round(sw.Elapsed.TotalMilliseconds, 1),
                ErrorMessage = $"連線失敗：{ex.Message}"
            });
        }
        catch (Exception ex)
        {
            sw.Stop();
            return RecordAndReturn(new RestApiResponse
            {
                IsSuccess = false,
                StatusCode = 0,
                ReasonPhrase = "Error",
                Method = methodName,
                RequestUrl = targetUri!.ToString(),
                ElapsedMs = Math.Round(sw.Elapsed.TotalMilliseconds, 1),
                ErrorMessage = $"執行請求時發生錯誤：{ex.Message}"
            });
        }
    }

    public static bool TryResolveUri(string? baseUrl, string? pathOrUrl, out Uri? resolvedUri, out string? error)
    {
        resolvedUri = null;
        error = null;

        string target = pathOrUrl?.Trim() ?? string.Empty;
        if (string.IsNullOrEmpty(target))
        {
            if (string.IsNullOrWhiteSpace(baseUrl))
            {
                error = "請輸入請求網址或路徑。";
                return false;
            }

            target = "/";
        }

        if (Uri.TryCreate(target, UriKind.Absolute, out Uri? absolute) &&
            (absolute.Scheme.Equals("http", StringComparison.OrdinalIgnoreCase) ||
             absolute.Scheme.Equals("https", StringComparison.OrdinalIgnoreCase)))
        {
            resolvedUri = absolute;
            return true;
        }

        string normalizedBase = NormalizeBaseUrl(baseUrl);
        if (string.IsNullOrEmpty(normalizedBase) ||
            !Uri.TryCreate(normalizedBase, UriKind.Absolute, out Uri? baseUri) ||
            (!baseUri.Scheme.Equals("http", StringComparison.OrdinalIgnoreCase) &&
             !baseUri.Scheme.Equals("https", StringComparison.OrdinalIgnoreCase)))
        {
            error = $"無法解析網址 '{target}'（請提供完整 http/https 網址或設定有效的 Base URL）。";
            return false;
        }

        string relative = target.StartsWith('/') ? target : "/" + target;
        if (Uri.TryCreate(normalizedBase + relative, UriKind.Absolute, out Uri? combined))
        {
            resolvedUri = combined;
            return true;
        }

        error = $"無效的網址組合：'{normalizedBase}{relative}'。";
        return false;
    }

    public static string NormalizeBaseUrl(string? baseUrl)
    {
        if (string.IsNullOrWhiteSpace(baseUrl))
        {
            return string.Empty;
        }

        return baseUrl.Trim().TrimEnd('/');
    }

    /// <summary>
    /// 解析多行「Header-Name: Value」格式文字為字典。
    /// </summary>
    public static Dictionary<string, string> ParseHeadersText(string? text)
    {
        var headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (string.IsNullOrWhiteSpace(text))
        {
            return headers;
        }

        string[] lines = text.Split(["\r\n", "\n"], StringSplitOptions.RemoveEmptyEntries);
        foreach (string rawLine in lines)
        {
            string line = rawLine.Trim();
            if (line.Length == 0 || line.StartsWith('#'))
            {
                continue;
            }

            int colonIdx = line.IndexOf(':');
            if (colonIdx <= 0)
            {
                continue;
            }

            string key = line[..colonIdx].Trim();
            string value = line[(colonIdx + 1)..].Trim();
            if (!string.IsNullOrEmpty(key))
            {
                headers[key] = value;
            }
        }

        return headers;
    }

    private static string StripCharsetParameter(string contentType)
    {
        if (MediaTypeHeaderValue.TryParse(contentType, out MediaTypeHeaderValue? parsed) &&
            !string.IsNullOrWhiteSpace(parsed.MediaType))
        {
            return parsed.MediaType;
        }

        return "application/json";
    }

    private static Dictionary<string, string> CollectResponseHeaders(HttpResponseMessage response)
    {
        var dict = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (KeyValuePair<string, IEnumerable<string>> h in response.Headers)
        {
            dict[h.Key] = string.Join(", ", h.Value);
        }

        foreach (KeyValuePair<string, IEnumerable<string>> h in response.Content.Headers)
        {
            dict[h.Key] = string.Join(", ", h.Value);
        }

        return dict;
    }

    private RestApiResponse RecordAndReturn(RestApiResponse response)
    {
        string summary = response.IsSuccess
            ? $"{response.ReasonPhrase} ({response.ResponseBody.Length} chars)"
            : response.ErrorMessage ?? response.ReasonPhrase;

        var entry = new RestApiLogEntry
        {
            Timestamp = DateTime.Now,
            Method = response.Method,
            Url = response.RequestUrl,
            StatusCode = response.StatusCode,
            ElapsedMs = response.ElapsedMs,
            IsSuccess = response.IsSuccess,
            Summary = summary
        };

        lock (_historyLock)
        {
            if (_history.Count >= MaxHistoryEntries)
            {
                _history.Dequeue();
            }

            _history.Enqueue(entry);
        }

        RequestCompleted?.Invoke(entry);
        return response;
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        if (_ownsHttpClient)
        {
            _httpClient.Dispose();
        }
    }
}
