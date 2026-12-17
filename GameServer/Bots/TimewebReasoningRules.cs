namespace GameServer;

internal enum BotReasoningMode { ProviderDefault, DeepSeekThinkingDisabled, QwenThinkingDisabled }

internal sealed record BotReasoningSettings(
    BotReasoningMode Mode, string Source, bool Verified, bool RequireDisabled, bool Allowed, string? BlockReason = null)
{
    internal bool RequestsDisabling => Mode != BotReasoningMode.ProviderDefault;
    internal string ModeName => Mode switch
    {
        BotReasoningMode.DeepSeekThinkingDisabled => "deepseek-thinking-disabled",
        BotReasoningMode.QwenThinkingDisabled => "qwen-thinking-disabled",
        _ => "provider-default"
    };

    internal void AddParameters(Dictionary<string, object?> payload)
    {
        switch (Mode)
        {
            case BotReasoningMode.DeepSeekThinkingDisabled:
                payload.Add("thinking", new { type = "disabled" });
                break;
            case BotReasoningMode.QwenThinkingDisabled:
                payload.Add("enable_thinking", false);
                break;
        }
    }
}

internal static class TimewebReasoningRules
{
    // Exact IDs only. Add entries after checking the actual Timeweb Gateway, not just vendor documentation.
    // deepseek/deepseek-flash: verified 2026-12-17 with thinking.type=disabled; see docs/ai-bots.md.
    private static readonly IReadOnlyDictionary<string, BotReasoningMode> VerifiedModels =
        new Dictionary<string, BotReasoningMode>(StringComparer.Ordinal)
        {
            ["deepseek/deepseek-flash"] = BotReasoningMode.DeepSeekThinkingDisabled
        };

    internal static BotReasoningSettings Resolve(string? model, string? configuredMode, bool requireDisabled)
    {
        var known = VerifiedModels.TryGetValue(model?.Trim() ?? "", out var verifiedMode);
        var mode = (configuredMode ?? "auto").Trim().ToLowerInvariant();
        if (mode == "auto")
        {
            if (known)
                return new(verifiedMode, "verified-rule", true, requireDisabled, true);
            return requireDisabled ? Block("unknown-model", requireDisabled)
                : new(BotReasoningMode.ProviderDefault, "provider-default", false, false, true);
        }

        BotReasoningMode selected;
        switch (mode)
        {
            case "deepseek-thinking-disabled": selected = BotReasoningMode.DeepSeekThinkingDisabled; break;
            case "qwen-thinking-disabled": selected = BotReasoningMode.QwenThinkingDisabled; break;
            case "provider-default": selected = BotReasoningMode.ProviderDefault; break;
            default: return Block("unknown-reasoning-mode", requireDisabled);
        }
        if (requireDisabled && selected == BotReasoningMode.ProviderDefault)
            return Block("provider-default-disallowed", requireDisabled);

        // A manual override explicitly selects a disabling adapter, but does not establish gateway compatibility.
        return new(selected, "manual-override", known && verifiedMode == selected, requireDisabled, true);
    }

    private static BotReasoningSettings Block(string reason, bool requireDisabled) =>
        new(BotReasoningMode.ProviderDefault, "blocked", false, requireDisabled, false, reason);
}
