using System.Diagnostics;
using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using SkillMatch.Core.Extraction;
using SkillMatch.Infrastructure.Configuration;

namespace SkillMatch.Infrastructure.Extraction;

/// <summary>
/// Claude Messages API provider over a plain <see cref="HttpClient"/> (SM-05 decision 1: no SDK dependency).
/// <list type="bullet">
/// <item>One <c>POST https://api.anthropic.com/v1/messages</c> per call; no automatic retry of any kind.</item>
/// <item>Body: model, max_tokens, the fixed system prompt, one user message (mode + source text as a JSON string),
/// <c>output_config.effort</c> and <c>output_config.format</c> (JSON schema). No tools, no prefill, no sampling parameters.
/// Adaptive thinking stays at the model default; thinking blocks are skipped and never returned, stored or logged.</item>
/// <item>The response must come from the configured model, stop with <c>end_turn</c>, and contain exactly one text block
/// besides thinking blocks. Refusals, truncation, tool calls and other blocks are failures.</item>
/// <item>Logs carry only category, HTTP status, stop reason, token counts, request-id and timing: never the key, headers,
/// prompt, source text or response body. Header logging is redacted at registration and redirects are disabled.</item>
/// </list>
/// </summary>
public sealed partial class AnthropicGenerativeAiProvider(
    IHttpClientFactory httpClientFactory,
    IOptions<AnthropicOptions> options,
    ILogger<AnthropicGenerativeAiProvider> logger) : IGenerativeAiProvider
{
    public const string HttpClientName = "anthropic";

    /// <summary>Largest response body read (bytes); the client buffer limit is set to this at registration.</summary>
    public const int MaxResponseBytes = 2_000_000;

    private readonly AnthropicOptions _options = options.Value;

    public string Name => "anthropic";

    /// <summary>The exact JSON body sent for an extraction (exposed for tests).</summary>
    public string BuildRequestBody(string mode, string sourceText)
    {
        var body = new JsonObject
        {
            ["model"] = _options.Model,
            ["max_tokens"] = _options.MaxOutputTokens,
            ["system"] = ExtractionPrompt.SystemPrompt,
            ["messages"] = new JsonArray(new JsonObject
            {
                ["role"] = "user",
                ["content"] = new JsonArray(new JsonObject { ["type"] = "text", ["text"] = ExtractionPrompt.BuildUserMessage(mode, sourceText) }),
            }),
            ["output_config"] = new JsonObject
            {
                ["effort"] = _options.Effort,
                ["format"] = new JsonObject { ["type"] = "json_schema", ["schema"] = ExtractionPrompt.Schema() },
            },
        };
        return body.ToJsonString();
    }

    public async Task<ProviderOutcome> ExtractSkillsAsync(string mode, string sourceText, CancellationToken cancellationToken)
    {
        if (!_options.IsConfigured)
        {
            throw new InvalidOperationException("The Anthropic provider is not configured; callers must check configuration first.");
        }

        var watch = Stopwatch.StartNew();
        var body = BuildRequestBody(mode, sourceText);
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(_options.TimeoutSeconds));
        using var http = httpClientFactory.CreateClient(HttpClientName);
        using var request = new HttpRequestMessage(HttpMethod.Post, new Uri(AnthropicOptions.Endpoint, UriKind.Absolute))
        {
            Content = new StringContent(body, Encoding.UTF8, "application/json"),
        };
        request.Headers.TryAddWithoutValidation("x-api-key", _options.ApiKey);
        request.Headers.TryAddWithoutValidation("anthropic-version", _options.ApiVersion);
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));

        ProviderOutcome outcome;
        try
        {
            using var response = await http.SendAsync(request, HttpCompletionOption.ResponseContentRead, timeout.Token);
            var requestId = Header(response, "request-id");
            var status = (int)response.StatusCode;
            if (response.StatusCode != HttpStatusCode.OK)
            {
                var errorType = await ReadErrorTypeAsync(response, timeout.Token);
                outcome = new ProviderOutcome(null, ClassifyStatus(response.StatusCode), null, null, requestId, null, status,
                    response.StatusCode == HttpStatusCode.TooManyRequests ? RetryAfter(response) : null, watch.ElapsedMilliseconds);
                LogFailureDetail(logger, status, errorType ?? "(none)");
            }
            else
            {
                var json = await response.Content.ReadAsStringAsync(timeout.Token);
                outcome = Interpret(json, requestId, status, watch.ElapsedMilliseconds);
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            LogCancelled(logger, mode, _options.Model!, watch.ElapsedMilliseconds);
            throw;
        }
        catch (OperationCanceledException)
        {
            outcome = new ProviderOutcome(null, ProviderFailures.Timeout, null, null, null, null, null, null, watch.ElapsedMilliseconds);
        }
        catch (HttpRequestException)
        {
            outcome = new ProviderOutcome(null, ProviderFailures.Unavailable, null, null, null, null, null, null, watch.ElapsedMilliseconds);
        }

        LogCall(logger, mode, _options.Model!, outcome.Failure ?? "ok", outcome.HttpStatus, outcome.StopReason ?? "-",
            outcome.Usage?.InputTokens, outcome.Usage?.OutputTokens, outcome.RequestId ?? "-", outcome.ProviderMs);
        return outcome;
    }

    /// <summary>Interprets a 200 response body. Exposed for tests.</summary>
    public ProviderOutcome Interpret(string json, string? requestId, int status, long ms)
    {
        ProviderOutcome Fail(string failure, ProviderUsage? usage = null, string? model = null, string? stop = null) =>
            new(null, failure, usage, model, requestId, stop, status, null, ms);

        JsonDocument document;
        try
        {
            document = JsonDocument.Parse(json);
        }
        catch (JsonException)
        {
            return Fail(ProviderFailures.UnexpectedResponse);
        }

        using (document)
        {
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object
                || !root.TryGetProperty("type", out var type) || type.ValueKind != JsonValueKind.String || type.GetString() != "message"
                || !root.TryGetProperty("content", out var content) || content.ValueKind != JsonValueKind.Array)
            {
                return Fail(ProviderFailures.UnexpectedResponse);
            }

            var usage = ReadUsage(root);
            var model = root.TryGetProperty("model", out var m) && m.ValueKind == JsonValueKind.String ? m.GetString() : null;
            var stop = root.TryGetProperty("stop_reason", out var s) && s.ValueKind == JsonValueKind.String ? s.GetString() : null;
            if (!string.Equals(model, _options.Model, StringComparison.Ordinal))
            {
                // Never accept a different (for example fallback) model silently.
                return Fail(ProviderFailures.ModelMismatch, usage, Safe(model), Safe(stop));
            }

            switch (stop)
            {
                case "refusal":
                    return Fail(ProviderFailures.ModelRefused, usage, model, stop);
                case "max_tokens" or "model_context_window_exceeded":
                    return Fail(ProviderFailures.OutputTruncated, usage, model, stop);
                case "end_turn":
                    break;
                default:
                    return Fail(ProviderFailures.InvalidModelOutput, usage, model, Safe(stop));
            }

            string? text = null;
            var textBlocks = 0;
            foreach (var block in content.EnumerateArray())
            {
                var blockType = block.ValueKind == JsonValueKind.Object && block.TryGetProperty("type", out var bt) && bt.ValueKind == JsonValueKind.String ? bt.GetString() : null;
                switch (blockType)
                {
                    case "thinking" or "redacted_thinking":
                        continue; // never read, returned, stored or logged
                    case "text" when block.TryGetProperty("text", out var t) && t.ValueKind == JsonValueKind.String:
                        textBlocks++;
                        text = t.GetString();
                        break;
                    default:
                        // tool_use, server tool blocks or anything unknown: rejected.
                        return Fail(ProviderFailures.InvalidModelOutput, usage, model, stop);
                }
            }

            return textBlocks == 1
                ? new ProviderOutcome(text, null, usage, model, requestId, stop, status, null, ms)
                : Fail(ProviderFailures.InvalidModelOutput, usage, model, stop);
        }
    }

    public static string ClassifyStatus(HttpStatusCode status) => (int)status switch
    {
        401 or 403 => ProviderFailures.AuthFailed,
        429 => ProviderFailures.RateLimited,
        >= 500 => ProviderFailures.Unavailable, // includes 529 overloaded
        >= 400 => ProviderFailures.RequestRejected,
        _ => ProviderFailures.UnexpectedResponse, // 1xx/2xx other than 200, and redirects (never followed)
    };

    private static ProviderUsage? ReadUsage(JsonElement root)
    {
        if (!root.TryGetProperty("usage", out var u) || u.ValueKind != JsonValueKind.Object
            || !TryLong(u, "input_tokens", out var input) || !TryLong(u, "output_tokens", out var output))
        {
            return null;
        }

        return new ProviderUsage(input, output,
            TryLong(u, "cache_read_input_tokens", out var cr) ? cr : null,
            TryLong(u, "cache_creation_input_tokens", out var cc) ? cc : null);
    }

    private static bool TryLong(JsonElement obj, string name, out long value)
    {
        value = 0;
        return obj.TryGetProperty(name, out var p) && p.ValueKind == JsonValueKind.Number && p.TryGetInt64(out value) && value >= 0;
    }

    private static async Task<string?> ReadErrorTypeAsync(HttpResponseMessage response, CancellationToken ct)
    {
        try
        {
            var text = await response.Content.ReadAsStringAsync(ct);
            using var doc = JsonDocument.Parse(text);
            return doc.RootElement.TryGetProperty("error", out var e) && e.ValueKind == JsonValueKind.Object
                && e.TryGetProperty("type", out var t) && t.ValueKind == JsonValueKind.String ? Safe(t.GetString()) : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static int? RetryAfter(HttpResponseMessage response)
    {
        var raw = Header(response, "retry-after");
        return int.TryParse(raw, NumberStyles.None, CultureInfo.InvariantCulture, out var seconds) && seconds is >= 0 and <= 86_400 ? seconds : null;
    }

    private static string? Header(HttpResponseMessage response, string name) =>
        response.Headers.TryGetValues(name, out var values) ? Safe(values.FirstOrDefault()) : null;

    /// <summary>Keeps only short identifier-like values (for logs and metadata); anything else becomes null.</summary>
    private static string? Safe(string? value) => value is not null && SafeToken().IsMatch(value) ? value : null;

    [GeneratedRegex("^[A-Za-z0-9_.:-]{1,128}$")]
    private static partial Regex SafeToken();

    [LoggerMessage(Level = LogLevel.Information, Message = "Claude extraction attempt: mode {Mode}, model {Model}, outcome {Outcome}, HTTP {Status}, stop {StopReason}, input tokens {InputTokens}, output tokens {OutputTokens}, request-id {RequestId}, {Ms} ms.")]
    private static partial void LogCall(ILogger logger, string mode, string model, string outcome, int? status, string stopReason, long? inputTokens, long? outputTokens, string requestId, long ms);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Claude provider returned HTTP {Status} (error type {ErrorType}).")]
    private static partial void LogFailureDetail(ILogger logger, int status, string errorType);

    [LoggerMessage(Level = LogLevel.Information, Message = "Claude extraction attempt cancelled by the caller: mode {Mode}, model {Model}, after {Ms} ms. Usage, if any, is unknown.")]
    private static partial void LogCancelled(ILogger logger, string mode, string model, long ms);
}
