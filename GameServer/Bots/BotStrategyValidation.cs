using System.Text.Json;

namespace GameServer;

internal static class BotStrategyValidation
{
    internal static BotStrategy? TryFreeze(BotStrategy? strategy)
    {
        if (strategy == null || string.IsNullOrWhiteSpace(strategy.Goal) ||
            strategy.Goal.Length > BotMemoryLimits.GoalChars ||
            !ValidList(strategy.NextSteps, BotMemoryLimits.NextSteps, BotMemoryLimits.NextStepChars) ||
            !ValidList(strategy.ResourcePriorities, BotMemoryLimits.ResourcePriorities, BotMemoryLimits.ResourcePriorityChars) ||
            !ValidList(strategy.ReconsiderWhen, BotMemoryLimits.ReconsiderConditions, BotMemoryLimits.ReconsiderConditionChars))
            return null;

        var frozen = strategy with
        {
            NextSteps = Array.AsReadOnly(strategy.NextSteps.ToArray()),
            ResourcePriorities = Array.AsReadOnly(strategy.ResourcePriorities.ToArray()),
            ReconsiderWhen = Array.AsReadOnly(strategy.ReconsiderWhen.ToArray())
        };
        // Leave room for metadata and at least the latest action, including JSON escaping.
        return JsonSerializer.Serialize(frozen, GameMcpDecision.Json).Length <= BotMemoryLimits.SnapshotChars - 1_500
            ? frozen : null;
    }

    private static bool ValidList(IReadOnlyList<string>? items, int maximum, int chars) =>
        items != null && items.Count <= maximum && items.All(s => !string.IsNullOrWhiteSpace(s) && s.Length <= chars);
}
