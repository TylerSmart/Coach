using System.Diagnostics;
using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using App.Core.Ai;
using App.Core.Exceptions;

namespace App.Infrastructure.Ai;

public sealed class CoachLlmClient(HttpClient httpClient, ICoachLlmRequestGate requestGate)
    : ICoachLlmClient
{
    private static readonly JsonSerializerOptions RequestJsonOptions = new()
    {
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    public async Task<LlmConnectionTestResultDto> ProbeAndListModelsAsync(
        LlmProvider provider,
        string baseUrl,
        string? apiKey,
        int timeoutSeconds = 15,
        CancellationToken cancellationToken = default
    )
    {
        var normalizedBase = NormalizeBaseUrl(provider, baseUrl);
        var sw = Stopwatch.StartNew();

        try
        {
            using var cts = new CancellationTokenSource(
                TimeSpan.FromSeconds(Math.Clamp(timeoutSeconds, 5, 60))
            );
            using var linkedCts = CancellationTokenSource.CreateLinkedTokenSource(
                cancellationToken,
                cts.Token
            );

            var models = new List<string>();
            if (provider == LlmProvider.Ollama)
            {
                using var request = new HttpRequestMessage(
                    HttpMethod.Get,
                    $"{normalizedBase}/api/tags"
                );
                using var response = await httpClient.SendAsync(request, linkedCts.Token);
                response.EnsureSuccessStatusCode();

                var json = await response.Content.ReadAsStringAsync(linkedCts.Token);
                using var doc = JsonDocument.Parse(json);
                if (
                    doc.RootElement.TryGetProperty("models", out var modelsProp)
                    && modelsProp.ValueKind == JsonValueKind.Array
                )
                {
                    foreach (var m in modelsProp.EnumerateArray())
                    {
                        if (
                            m.TryGetProperty("name", out var np)
                            && np.ValueKind == JsonValueKind.String
                        )
                        {
                            var name = np.GetString();
                            if (!string.IsNullOrWhiteSpace(name))
                            {
                                models.Add(name);
                            }
                        }
                    }
                }
            }
            else
            {
                using var request = new HttpRequestMessage(
                    HttpMethod.Get,
                    $"{normalizedBase}/models"
                );
                if (!string.IsNullOrWhiteSpace(apiKey))
                {
                    request.Headers.Authorization = new AuthenticationHeaderValue(
                        "Bearer",
                        apiKey.Trim()
                    );
                }

                using var response = await httpClient.SendAsync(request, linkedCts.Token);
                response.EnsureSuccessStatusCode();

                var json = await response.Content.ReadAsStringAsync(linkedCts.Token);
                using var doc = JsonDocument.Parse(json);
                if (
                    doc.RootElement.TryGetProperty("data", out var dataProp)
                    && dataProp.ValueKind == JsonValueKind.Array
                )
                {
                    foreach (var m in dataProp.EnumerateArray())
                    {
                        if (
                            m.TryGetProperty("id", out var idProp)
                            && idProp.ValueKind == JsonValueKind.String
                        )
                        {
                            var id = idProp.GetString();
                            if (!string.IsNullOrWhiteSpace(id))
                            {
                                models.Add(id);
                            }
                        }
                    }
                }
            }

            sw.Stop();
            models.Sort(StringComparer.OrdinalIgnoreCase);

            return new LlmConnectionTestResultDto(
                IsReachable: true,
                Provider: provider,
                NormalizedBaseUrl: normalizedBase,
                LatencyMs: (int)sw.ElapsedMilliseconds,
                Models: models,
                ErrorMessage: null
            );
        }
        catch (Exception ex)
            when (ex is HttpRequestException or TaskCanceledException or JsonException)
        {
            sw.Stop();
            var msg =
                ex is TaskCanceledException && !cancellationToken.IsCancellationRequested
                    ? $"Connection timed out after {timeoutSeconds}s."
                    : ex.Message;

            return new LlmConnectionTestResultDto(
                IsReachable: false,
                Provider: provider,
                NormalizedBaseUrl: normalizedBase,
                LatencyMs: (int)sw.ElapsedMilliseconds,
                Models: [],
                ErrorMessage: msg
            );
        }
    }

    public async Task<LlmChatResult> SendChatAsync(
        EffectiveLlmProfileConfig config,
        IReadOnlyList<LlmChatMessage> messages,
        bool expectJson = false,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentNullException.ThrowIfNull(config);
        ArgumentNullException.ThrowIfNull(messages);

        using var _ = await requestGate.AcquireAsync(config, cancellationToken);
        var normalizedBase = NormalizeBaseUrl(config.Provider, config.BaseUrl);
        var sw = Stopwatch.StartNew();

        using var timeoutCts = new CancellationTokenSource(
            TimeSpan.FromSeconds(Math.Clamp(config.RequestTimeoutSeconds, 5, 1800))
        );
        using var linkedCts = CancellationTokenSource.CreateLinkedTokenSource(
            cancellationToken,
            timeoutCts.Token
        );

        try
        {
            if (config.Provider == LlmProvider.Ollama)
            {
                var optionsObj = new Dictionary<string, object?>
                {
                    ["num_ctx"] = config.ContextWindowTokens,
                };
                if (config.Temperature.HasValue)
                {
                    optionsObj["temperature"] = config.Temperature.Value;
                }
                if (config.TopP.HasValue)
                {
                    optionsObj["top_p"] = config.TopP.Value;
                }
                if (config.TopK.HasValue)
                {
                    optionsObj["top_k"] = config.TopK.Value;
                }
                if (config.OllamaCpuOnly)
                {
                    optionsObj["num_gpu"] = 0;
                }
                else if (config.OllamaGpuLayers.HasValue)
                {
                    optionsObj["num_gpu"] = config.OllamaGpuLayers.Value;
                }

                var payload = new Dictionary<string, object?>
                {
                    ["model"] = config.ModelName,
                    ["messages"] = messages.Select(m => new { role = m.Role, content = m.Content }),
                    ["stream"] = false,
                    ["keep_alive"] = string.IsNullOrWhiteSpace(config.OllamaKeepAlive)
                        ? "5m"
                        : config.OllamaKeepAlive,
                    ["think"] = config.EnableThinking,
                    ["options"] = optionsObj,
                };
                if (expectJson)
                {
                    payload["format"] = "json";
                }

                var requestJson = JsonSerializer.Serialize(payload, RequestJsonOptions);
                using var req = new HttpRequestMessage(
                    HttpMethod.Post,
                    $"{normalizedBase}/api/chat"
                )
                {
                    Content = new StringContent(requestJson, Encoding.UTF8, "application/json"),
                };
                using var resp = await httpClient.SendAsync(req, linkedCts.Token);
                await EnsureSuccessOrHostUnavailableAsync(resp, linkedCts.Token);

                var rawBody = await resp.Content.ReadAsStringAsync(linkedCts.Token);
                using var doc = JsonDocument.Parse(rawBody);
                var content =
                    doc.RootElement.TryGetProperty("message", out var msgProp)
                    && msgProp.TryGetProperty("content", out var contentProp)
                    && contentProp.ValueKind == JsonValueKind.String
                        ? contentProp.GetString() ?? string.Empty
                        : string.Empty;

                sw.Stop();
                return new LlmChatResult(content, config.ModelName, sw.ElapsedMilliseconds);
            }
            else
            {
                var payload = new Dictionary<string, object?>
                {
                    ["model"] = config.ModelName,
                    ["messages"] = messages.Select(m => new { role = m.Role, content = m.Content }),
                    ["stream"] = false,
                };
                if (config.Temperature.HasValue)
                {
                    payload["temperature"] = config.Temperature.Value;
                }
                if (config.TopP.HasValue)
                {
                    payload["top_p"] = config.TopP.Value;
                }
                if (expectJson)
                {
                    payload["response_format"] = new { type = "json_object" };
                }

                var requestJson = JsonSerializer.Serialize(payload, RequestJsonOptions);
                using var req = new HttpRequestMessage(
                    HttpMethod.Post,
                    $"{normalizedBase}/chat/completions"
                )
                {
                    Content = new StringContent(requestJson, Encoding.UTF8, "application/json"),
                };
                if (!string.IsNullOrWhiteSpace(config.ApiKey))
                {
                    req.Headers.Authorization = new AuthenticationHeaderValue(
                        "Bearer",
                        config.ApiKey.Trim()
                    );
                }

                using var resp = await httpClient.SendAsync(req, linkedCts.Token);
                await EnsureSuccessOrHostUnavailableAsync(resp, linkedCts.Token);

                var rawBody = await resp.Content.ReadAsStringAsync(linkedCts.Token);
                using var doc = JsonDocument.Parse(rawBody);
                string content = string.Empty;
                if (
                    doc.RootElement.TryGetProperty("choices", out var choices)
                    && choices.ValueKind == JsonValueKind.Array
                    && choices.GetArrayLength() > 0
                    && choices[0].TryGetProperty("message", out var msgProp)
                    && msgProp.TryGetProperty("content", out var contentProp)
                    && contentProp.ValueKind == JsonValueKind.String
                )
                {
                    content = contentProp.GetString() ?? string.Empty;
                }

                sw.Stop();
                return new LlmChatResult(content, config.ModelName, sw.ElapsedMilliseconds);
            }
        }
        catch (HttpRequestException ex)
        {
            throw new LlmHostUnavailableException($"Local LLM host unreachable: {ex.Message}", ex);
        }
        catch (TaskCanceledException ex) when (!cancellationToken.IsCancellationRequested)
        {
            throw new LlmHostUnavailableException(
                $"Local LLM request timed out after {config.RequestTimeoutSeconds}s.",
                ex
            );
        }
    }

    private static async Task EnsureSuccessOrHostUnavailableAsync(
        HttpResponseMessage response,
        CancellationToken cancellationToken
    )
    {
        if (response.IsSuccessStatusCode)
        {
            return;
        }

        var body = await response.Content.ReadAsStringAsync(cancellationToken);
        var snippet = body.Length > 300 ? body[..300] : body;

        if (
            response.StatusCode
            is HttpStatusCode.TooManyRequests
                or HttpStatusCode.BadGateway
                or HttpStatusCode.ServiceUnavailable
                or HttpStatusCode.GatewayTimeout
        )
        {
            throw new LlmHostUnavailableException(
                $"Local LLM host returned HTTP {(int)response.StatusCode}: {snippet}",
                isQuotaExhausted: response.StatusCode == HttpStatusCode.TooManyRequests
            );
        }

        throw new DomainValidationException(
            $"Local LLM endpoint returned HTTP {(int)response.StatusCode}: {snippet}",
            "LLM request failed"
        );
    }

    private static string NormalizeBaseUrl(LlmProvider provider, string baseUrl)
    {
        if (
            string.IsNullOrWhiteSpace(baseUrl)
            || !Uri.TryCreate(baseUrl.Trim(), UriKind.Absolute, out var uri)
            || (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps)
        )
        {
            throw new DomainValidationException(
                "BaseUrl must be a valid http or https URL.",
                "Invalid LLM URL"
            );
        }

        var trimmed = baseUrl.Trim().TrimEnd('/');
        if (
            provider == LlmProvider.OpenAiCompatible
            && !trimmed.EndsWith("/v1", StringComparison.OrdinalIgnoreCase)
        )
        {
            trimmed += "/v1";
        }

        return trimmed;
    }
}
