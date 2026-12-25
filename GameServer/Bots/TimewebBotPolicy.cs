using System.Net.Http.Headers;
using System.Diagnostics;
using System.Net.Http.Json;
using System.Text.Json;

namespace GameServer;

internal interface IModelBotPolicy
{
    bool IsEnabled { get; }
    Task<BotModelDecision?> ChooseAsync(BotDecisionContext context, CancellationToken token);
}

internal sealed class BotRoundBudget(int round)
{
    internal int Round { get; } = round;
    internal int Attempts { get; set; }
}

internal sealed class ModelRequestBudget
{
    private readonly object _gate = new();
    private DateOnly _date;
    private int _attempts;

    internal bool TryReserve(DateOnly day, int maximum, BotRoundBudget? round = null, int roundLimit = int.MaxValue)
    {
        lock (_gate)
        {
            if (day > _date)
            {
                _date = day;
                _attempts = 0;
            }
            if (_attempts >= maximum || (round != null && round.Attempts >= roundLimit))
                return false;
            _attempts++;
            if (round != null) round.Attempts++;
            return true;
        }
    }
}

internal sealed class TimewebBotPolicy(HttpClient client, IConfiguration config, ModelRequestBudget budget,
    ILogger<TimewebBotPolicy> logger) : IModelBotPolicy
{
    private const int MaxResponseBytes = 32_768;
    private const int MaxDecisionChars = 8_192;
    private static readonly Uri Endpoint = new("https://api.timeweb.ai/v1/chat/completions");
    private readonly string? _key = config["Bots:Timeweb:ApiKey"];
    private readonly string? _model = config["Bots:Timeweb:Model"]?.Trim();
    private readonly bool _enabled = config.GetValue<bool>("Bots:Timeweb:Enabled");
    private readonly bool _memoryEnabled = config.GetValue<bool>("Bots:Memory:Enabled");
    private readonly int _dailyAttempts = Math.Clamp(config.GetValue("Bots:Timeweb:MaxRequestsPerDay", 30), 0, 1000);
    private readonly int _roundLimit = config.GetValue("Bots:Timeweb:MaxRequestsPerBotPerRound", 4);
    private readonly BotReasoningSettings _reasoning = ResolveReasoning(config, logger);
    private int _reasoningViolation;

    public bool IsEnabled => _enabled && !string.IsNullOrWhiteSpace(_key) &&
        !string.IsNullOrWhiteSpace(_model) && _dailyAttempts > 0 && _roundLimit > 0 && _reasoning.Allowed &&
        Volatile.Read(ref _reasoningViolation) == 0;

    private static BotReasoningSettings ResolveReasoning(IConfiguration configuration, ILogger<TimewebBotPolicy> log)
    {
        var result = TimewebReasoningRules.Resolve(configuration["Bots:Timeweb:Model"],
            configuration["Bots:Timeweb:ReasoningMode"],
            configuration.GetValue("Bots:Timeweb:RequireReasoningDisabled", true));
        if (configuration.GetValue<bool>("Bots:Timeweb:Enabled"))
        {
            if (!result.Allowed)
                log.LogWarning("[BOT_REASONING] Requests blocked: {Reason}; using local policy. Configure ReasoningMode or explicitly allow provider defaults.",
                    result.BlockReason);
            else
                log.LogInformation("[BOT_REASONING] Mode={ReasoningMode} Source={ReasoningSource} Verified={Verified} RequireDisabled={RequireDisabled}",
                    result.ModeName, result.Source, result.Verified, result.RequireDisabled);
        }
        return result;
    }

    public async Task<BotModelDecision?> ChooseAsync(BotDecisionContext context, CancellationToken token)
    {
        if (!IsEnabled)
            return null;
        var userMessage = BotDecisionPrompt.BuildUserMessage(context, _memoryEnabled);
        if (userMessage == null)
        {
            logger.LogDebug("[BOT_MODEL] Request skipped: {Reason}.", "prompt-limit");
            return null;
        }
        if (!budget.TryReserve(DateOnly.FromDateTime(DateTime.UtcNow), _dailyAttempts, context.RoundBudget, _roundLimit))
        {
            logger.LogDebug("[BOT_MODEL] Request skipped: daily or per-bot round budget exhausted.");
            return null;
        }

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
        timeout.CancelAfter(TimeSpan.FromSeconds(5));
        var started = Stopwatch.GetTimestamp();
        var outcome = "unusable-response";
        var failure = "none";
        var finishReason = "unknown";
        int? outputTokens = null, reasoningTokens = null;
        var contentChars = 0;
        var instruction = _memoryEnabled ? BotDecisionPrompt.SystemInstruction : BotDecisionPrompt.StatelessInstruction;
        var memoryStart = userMessage.IndexOf(BotDecisionPrompt.MemoryHeading, StringComparison.Ordinal);
        var memoryChars = memoryStart < 0 ? 0 : userMessage.Length - memoryStart - BotDecisionPrompt.MemoryHeading.Length;
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, Endpoint);
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", _key);
            var payload = new Dictionary<string, object?>
            {
                ["model"] = _model,
                ["stream"] = false,
                ["max_tokens"] = _memoryEnabled ? 512 : 128,
                ["messages"] = new[]
                {
                    new { role = "system", content = instruction },
                    new { role = "user", content = userMessage }
                }
            };
            _reasoning.AddParameters(payload);
            request.Content = JsonContent.Create(payload);
            using var response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, timeout.Token);
            if (!response.IsSuccessStatusCode)
            {
                outcome = "http-error";
                logger.LogWarning("Timeweb bot request declined ({StatusCode}); using local policy.", (int)response.StatusCode);
                return null;
            }

            await using var stream = await response.Content.ReadAsStreamAsync(timeout.Token);
            var buffer = new byte[MaxResponseBytes + 1];
            var bytes = await stream.ReadAtLeastAsync(buffer, buffer.Length, false, timeout.Token);
            if (bytes > MaxResponseBytes)
            {
                outcome = "response-too-large";
                return null;
            }
            using var envelope = JsonDocument.Parse(buffer.AsMemory(0, bytes));
            var root = envelope.RootElement;
            if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty("choices", out var choices) ||
                choices.ValueKind != JsonValueKind.Array || choices.GetArrayLength() == 0 ||
                choices[0].ValueKind != JsonValueKind.Object)
            {
                outcome = "envelope-invalid";
                return null;
            }
            var choice = choices[0];
            if (choice.TryGetProperty("finish_reason", out var finish) && finish.ValueKind == JsonValueKind.String)
                finishReason = finish.GetString() is "stop" or "length" or "tool_calls" or "content_filter"
                    ? finish.GetString()! : "other";
            if (root.TryGetProperty("usage", out var usage) && usage.ValueKind == JsonValueKind.Object)
            {
                outputTokens = TokenCount(usage, "completion_tokens");
                if (usage.TryGetProperty("completion_tokens_details", out var details) && details.ValueKind == JsonValueKind.Object)
                    reasoningTokens = TokenCount(details, "reasoning_tokens");
            }
            var hasMessage = choice.TryGetProperty("message", out var message) && message.ValueKind == JsonValueKind.Object;
            JsonElement content = default;
            var hasContent = hasMessage && message.TryGetProperty("content", out content) && content.ValueKind == JsonValueKind.String;
            var text = hasContent ? content.GetString() : null;
            contentChars = text?.Length ?? 0;
            var observedReasoning = reasoningTokens > 0 || hasMessage &&
                message.TryGetProperty("reasoning_content", out var trace) && trace.ValueKind == JsonValueKind.String &&
                !string.IsNullOrWhiteSpace(trace.GetString());
            if (_reasoning.RequestsDisabling && observedReasoning)
            {
                logger.LogWarning("[BOT_REASONING] Provider returned reasoning despite disabling it. Mode={ReasoningMode} Source={ReasoningSource} RequireDisabled={RequireDisabled}",
                    _reasoning.ModeName, _reasoning.Source, _reasoning.RequireDisabled);
                if (_reasoning.RequireDisabled)
                {
                    // Fail closed after an explicit contradiction. No automatic retry or fallback to provider defaults.
                    Interlocked.Exchange(ref _reasoningViolation, 1);
                    outcome = "reasoning-not-disabled";
                    failure = "reasoning-observed";
                    return null;
                }
            }
            if (!hasContent)
            {
                failure = "message-content-missing";
                outcome = finishReason == "length" ? "output-token-limit" : failure;
                return null;
            }
            var decision = ParseDecision(text, out failure);
            outcome = decision != null ? "choice-parsed" : finishReason == "length" ? "output-token-limit" : failure;
            return !_memoryEnabled && decision != null ? decision with { ProposedStrategy = null } : decision;
        }
        catch (OperationCanceledException) when (!token.IsCancellationRequested)
        {
            outcome = "timeout";
            logger.LogWarning("Timeweb bot request timed out; using local policy.");
            return null;
        }
        catch (OperationCanceledException)
        {
            outcome = "cancelled";
            throw;
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException or JsonException or InvalidOperationException or FormatException)
        {
            outcome = ex is JsonException ? "envelope-json-invalid" : "response-error";
            failure = ex.GetType().Name;
            // Do not log request/response data or exception contents from the provider.
            logger.LogWarning("Timeweb bot response unusable ({Failure}); using local policy.", ex.GetType().Name);
            return null;
        }
        finally
        {
            logger.LogInformation("[BOT_MODEL] Outcome={Outcome} ElapsedMs={ElapsedMs} MemoryEnabled={MemoryEnabled} MemoryChars={MemoryChars} PromptChars={PromptChars} FinishReason={FinishReason} ContentChars={ContentChars} OutputTokens={OutputTokens} ReasoningTokens={ReasoningTokens} Failure={Failure} ReasoningMode={ReasoningMode} ReasoningSource={ReasoningSource} ReasoningVerified={ReasoningVerified}",
                outcome, (long)Stopwatch.GetElapsedTime(started).TotalMilliseconds, _memoryEnabled, memoryChars,
                instruction.Length + userMessage.Length, finishReason, contentChars, outputTokens, reasoningTokens, failure,
                _reasoning.ModeName, _reasoning.Source, _reasoning.Verified);
        }
    }

    private static int? TokenCount(JsonElement root, string name) =>
        root.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.Number &&
        value.TryGetInt32(out var count) && count >= 0 ? count : null;

    internal static BotModelDecision? ParseDecision(string? content) => ParseDecision(content, out _);

    internal static BotModelDecision? ParseDecision(string? content, out string failure)
    {
        failure = "content-empty";
        if (string.IsNullOrWhiteSpace(content))
            return null;
        failure = "decision-too-large";
        if (content.Length > MaxDecisionChars)
            return null;
        try
        {
            failure = "decision-json-invalid";
            using var json = JsonDocument.Parse(content, new() { MaxDepth = 16 });
            var root = json.RootElement;
            failure = "decision-schema-invalid";
            if (!HasOnlyUniqueProperties(root, ["action_id", "memory"]) ||
                !root.TryGetProperty("action_id", out var action) || action.ValueKind != JsonValueKind.Number ||
                !action.TryGetInt32(out var id) || id <= 0)
                return null;
            // An invalid strategy must not discard an otherwise valid selected action.
            failure = "none";
            return new(id, root.TryGetProperty("memory", out var memory) ? ParseStrategy(memory) : null);
        }
        catch (JsonException) { return null; }
    }

    private static BotStrategy? ParseStrategy(JsonElement memory)
    {
        if (!HasOnlyUniqueProperties(memory, ["goal", "nextSteps", "resourcePriorities", "reconsiderWhen"]) ||
            !memory.TryGetProperty("goal", out var goal) || goal.ValueKind != JsonValueKind.String ||
            !ReadStrings(memory, "nextSteps", BotMemoryLimits.NextSteps, out var steps) ||
            !ReadStrings(memory, "resourcePriorities", BotMemoryLimits.ResourcePriorities, out var priorities) ||
            !ReadStrings(memory, "reconsiderWhen", BotMemoryLimits.ReconsiderConditions, out var conditions))
            return null;
        return BotStrategyValidation.TryFreeze(new(goal.GetString()!, steps, priorities, conditions));
    }

    private static bool ReadStrings(JsonElement root, string name, int maximum, out IReadOnlyList<string> values)
    {
        values = Array.Empty<string>();
        if (!root.TryGetProperty(name, out var array) || array.ValueKind != JsonValueKind.Array ||
            array.GetArrayLength() > maximum || array.EnumerateArray().Any(v => v.ValueKind != JsonValueKind.String))
            return false;
        values = array.EnumerateArray().Select(v => v.GetString()!).ToArray();
        return true;
    }

    private static bool HasOnlyUniqueProperties(JsonElement element, string[] allowed)
    {
        if (element.ValueKind != JsonValueKind.Object)
            return false;
        var names = new HashSet<string>(StringComparer.Ordinal);
        return element.EnumerateObject().All(p => allowed.Contains(p.Name) && names.Add(p.Name));
    }
}
