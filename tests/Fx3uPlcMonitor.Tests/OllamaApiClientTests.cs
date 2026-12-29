using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using Fx3uPlcMonitor.Api;
using Xunit;

namespace Fx3uPlcMonitor.Tests;

public class OllamaApiClientTests
{
    private sealed class StubHttpMessageHandler(
        Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> handler) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            => handler(request, cancellationToken);
    }

    private static HttpResponseMessage JsonResponse(string json, HttpStatusCode status = HttpStatusCode.OK)
        => new(status)
        {
            Content = new StringContent(json, Encoding.UTF8, "application/json")
        };

    [Fact]
    public async Task RestApiClient_SupportsGetPostPutPatchDeleteHead()
    {
        var recorded = new List<(string Method, string Url, string? Body, string? HeaderVal)>();

        using var handler = new StubHttpMessageHandler(async (req, ct) =>
        {
            string? body = req.Content is null ? null : await req.Content.ReadAsStringAsync(ct);
            string? custom = req.Headers.TryGetValues("X-Test-Header", out var vals)
                ? string.Join(",", vals)
                : null;
            recorded.Add((req.Method.Method, req.RequestUri!.ToString(), body, custom));
            return JsonResponse("{\"ok\":true}");
        });

        using var http = new HttpClient(handler);
        using var client = new RestApiClient("http://127.0.0.1:11434/", http);
        var events = new List<RestApiLogEntry>();
        client.RequestCompleted += events.Add;

        var headers = new Dictionary<string, string> { ["X-Test-Header"] = "fx3u" };

        Assert.True((await client.GetAsync("/api/tags", headers)).IsSuccess);
        Assert.True((await client.PostJsonAsync("/api/generate", "{\"a\":1}", headers)).IsSuccess);
        Assert.True((await client.PutJsonAsync("/items/1", "{\"a\":2}", headers)).IsSuccess);
        Assert.True((await client.PatchJsonAsync("/items/1", "{\"a\":3}", headers)).IsSuccess);
        Assert.True((await client.DeleteAsync("/items/1", headers)).IsSuccess);
        Assert.True((await client.SendAsync(new RestApiRequest { Method = "HEAD", Url = "/api/tags", Headers = headers })).IsSuccess);

        Assert.Equal(6, recorded.Count);
        Assert.Equal(("GET", "http://127.0.0.1:11434/api/tags", null, "fx3u"), recorded[0]);
        Assert.Equal(("POST", "http://127.0.0.1:11434/api/generate", "{\"a\":1}", "fx3u"), recorded[1]);
        Assert.Equal(("PUT", "http://127.0.0.1:11434/items/1", "{\"a\":2}", "fx3u"), recorded[2]);
        Assert.Equal(("PATCH", "http://127.0.0.1:11434/items/1", "{\"a\":3}", "fx3u"), recorded[3]);
        Assert.Equal(("DELETE", "http://127.0.0.1:11434/items/1", null, "fx3u"), recorded[4]);
        Assert.Equal(("HEAD", "http://127.0.0.1:11434/api/tags", null, "fx3u"), recorded[5]);
        Assert.Equal(6, events.Count);
        Assert.Equal(6, client.GetHistorySnapshot().Count);
    }

    [Fact]
    public async Task RestApiClient_FullUrlOverridesBaseUrl_AndHandlesHttpErrors()
    {
        string? seenUrl = null;
        using var handler = new StubHttpMessageHandler((req, _) =>
        {
            seenUrl = req.RequestUri!.ToString();
            return Task.FromResult(JsonResponse("{\"error\":\"model not found\"}", HttpStatusCode.NotFound));
        });

        using var http = new HttpClient(handler);
        using var client = new RestApiClient("http://127.0.0.1:11434", http);

        RestApiResponse resp = await client.GetAsync("https://example.com/custom/endpoint");
        Assert.Equal("https://example.com/custom/endpoint", seenUrl);
        Assert.False(resp.IsSuccess);
        Assert.Equal(404, resp.StatusCode);
        Assert.Contains("404", resp.ErrorMessage);
    }

    [Fact]
    public async Task RestApiClient_HandlesCancellationAndNetworkFailure()
    {
        using var cancelHandler = new StubHttpMessageHandler(async (_, ct) =>
        {
            await Task.Delay(TimeSpan.FromSeconds(30), ct);
            return JsonResponse("{}");
        });

        using var cancelHttp = new HttpClient(cancelHandler);
        using var cancelClient = new RestApiClient("http://127.0.0.1:11434", cancelHttp);
        using var cts = new CancellationTokenSource();
        cts.Cancel();

        RestApiResponse cancelled = await cancelClient.GetAsync("/api/tags", ct: cts.Token);
        Assert.False(cancelled.IsSuccess);
        Assert.True(cancelled.WasCancelled);

        using var failHandler = new StubHttpMessageHandler((_, _) =>
            throw new HttpRequestException("Connection refused"));
        using var failHttp = new HttpClient(failHandler);
        using var failClient = new RestApiClient("http://127.0.0.1:11434", failHttp);

        RestApiResponse failed = await failClient.GetAsync("/api/tags");
        Assert.False(failed.IsSuccess);
        Assert.Equal(0, failed.StatusCode);
        Assert.Contains("Connection refused", failed.ErrorMessage);
    }

    [Fact]
    public void ParseHeadersText_ParsesValidLinesAndSkipsComments()
    {
        string raw = """
            # comment line
            Accept: application/json
            Authorization: Bearer token:with:colon
            invalid-line-without-colon
            X-Custom:   value123  
            """;

        Dictionary<string, string> parsed = RestApiClient.ParseHeadersText(raw);
        Assert.Equal(3, parsed.Count);
        Assert.Equal("application/json", parsed["Accept"]);
        Assert.Equal("Bearer token:with:colon", parsed["Authorization"]);
        Assert.Equal("value123", parsed["X-Custom"]);
    }

    [Fact]
    public async Task OllamaApiClient_GetTags_ParsesModelsAndSummary()
    {
        const string tagsJson = """
            {
              "models": [
                {
                  "name": "gemma4:e4b",
                  "model": "gemma4:e4b",
                  "size": 5368709120,
                  "details": {
                    "parameter_size": "4.5B",
                    "quantization_level": "Q4_K_M"
                  }
                }
              ]
            }
            """;

        using var handler = new StubHttpMessageHandler((req, _) =>
        {
            Assert.Equal(HttpMethod.Get, req.Method);
            Assert.Equal("http://127.0.0.1:11434/api/tags", req.RequestUri!.ToString());
            return Task.FromResult(JsonResponse(tagsJson));
        });

        using var http = new HttpClient(handler);
        using var ollama = new OllamaApiClient(httpClient: http);

        OllamaApiResult<OllamaTagsResponse> result = await ollama.GetTagsAsync();
        Assert.True(result.IsSuccess);
        Assert.Single(result.Data!.Models);
        Assert.Equal("gemma4:e4b", result.Data.Models[0].Name);

        string summary = OllamaApiClient.BuildReadableSummary(result.RawResponse);
        Assert.Contains("gemma4:e4b", summary);
        Assert.Contains("5.00 GB", summary);
        Assert.Contains("4.5B", summary);
    }

    [Fact]
    public async Task OllamaApiClient_Generate_SendsExpectedJsonAndParsesResponse()
    {
        string? capturedBody = null;
        const string genResponse = """
            {
              "model": "gemma4:e4b",
              "response": "五股是位於新北市西北側、以工業區與觀音山綠意聞名的行政區。",
              "done": true,
              "total_duration": 1500000000,
              "eval_count": 25,
              "eval_duration": 500000000
            }
            """;

        using var handler = new StubHttpMessageHandler(async (req, ct) =>
        {
            Assert.Equal(HttpMethod.Post, req.Method);
            Assert.Equal("http://127.0.0.1:11434/api/generate", req.RequestUri!.ToString());
            capturedBody = await req.Content!.ReadAsStringAsync(ct);
            return JsonResponse(genResponse);
        });

        using var http = new HttpClient(handler);
        using var ollama = new OllamaApiClient(httpClient: http);

        OllamaApiResult<OllamaGenerateResponse> result = await ollama.GenerateAsync(
            model: "gemma4:e4b",
            prompt: "一句話介紹五股",
            stream: false);

        Assert.True(result.IsSuccess);
        Assert.Contains("五股", result.Data!.Response);

        using JsonDocument doc = JsonDocument.Parse(capturedBody!);
        Assert.Equal("gemma4:e4b", doc.RootElement.GetProperty("model").GetString());
        Assert.Equal("一句話介紹五股", doc.RootElement.GetProperty("prompt").GetString());
        Assert.False(doc.RootElement.GetProperty("stream").GetBoolean());

        string summary = OllamaApiClient.BuildReadableSummary(result.RawResponse);
        Assert.Contains("五股是位於新北市", summary);
        Assert.Contains("50.0 tok/s", summary);
    }

    [Fact]
    public async Task OllamaApiClient_Chat_SendsSystemAndUserMessagesAndParsesResponse()
    {
        string? capturedBody = null;
        const string chatResponse = """
            {
              "model": "gemma4:e4b",
              "message": {
                "role": "assistant",
                "content": "五股位於新北市，結合產業聚落與自然生態。"
              },
              "done": true,
              "total_duration": 2000000000,
              "eval_count": 20,
              "eval_duration": 1000000000
            }
            """;

        using var handler = new StubHttpMessageHandler(async (req, ct) =>
        {
            Assert.Equal(HttpMethod.Post, req.Method);
            Assert.Equal("http://127.0.0.1:11434/api/chat", req.RequestUri!.ToString());
            capturedBody = await req.Content!.ReadAsStringAsync(ct);
            return JsonResponse(chatResponse);
        });

        using var http = new HttpClient(handler);
        using var ollama = new OllamaApiClient(httpClient: http);

        var messages = new[]
        {
            OllamaChatMessage.System("請用繁體中文一句話回覆"),
            OllamaChatMessage.User("介紹五股")
        };

        OllamaApiResult<OllamaChatResponse> result = await ollama.ChatAsync(
            model: "gemma4:e4b",
            messages: messages,
            stream: false);

        Assert.True(result.IsSuccess);
        Assert.Equal("assistant", result.Data!.Message!.Role);
        Assert.Contains("五股", result.Data.Message.Content);

        using JsonDocument doc = JsonDocument.Parse(capturedBody!);
        Assert.Equal("gemma4:e4b", doc.RootElement.GetProperty("model").GetString());
        Assert.False(doc.RootElement.GetProperty("stream").GetBoolean());
        JsonElement msgs = doc.RootElement.GetProperty("messages");
        Assert.Equal(2, msgs.GetArrayLength());
        Assert.Equal("system", msgs[0].GetProperty("role").GetString());
        Assert.Equal("user", msgs[1].GetProperty("role").GetString());
    }

    [Fact]
    public void CreateDefaultJsonTemplates_MatchExpectedOllamaSchema()
    {
        string genJson = OllamaApiClient.CreateDefaultGenerateJson();
        using (JsonDocument genDoc = JsonDocument.Parse(genJson))
        {
            Assert.Equal("gemma4:e4b", genDoc.RootElement.GetProperty("model").GetString());
            Assert.Equal("一句話介紹五股", genDoc.RootElement.GetProperty("prompt").GetString());
            Assert.False(genDoc.RootElement.GetProperty("stream").GetBoolean());
        }

        string chatJson = OllamaApiClient.CreateDefaultChatJson();
        using (JsonDocument chatDoc = JsonDocument.Parse(chatJson))
        {
            Assert.Equal("gemma4:e4b", chatDoc.RootElement.GetProperty("model").GetString());
            Assert.False(chatDoc.RootElement.GetProperty("stream").GetBoolean());
            Assert.Equal(2, chatDoc.RootElement.GetProperty("messages").GetArrayLength());
        }
    }
}
