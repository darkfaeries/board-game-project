using System.Text.Json;

namespace GameServer;

internal enum BotActionSource { Model, Random, Forced }

// A strategy is advisory context, never a source of game commands or action IDs.
internal sealed record BotStrategy(
    string Goal,
    IReadOnlyList<string> NextSteps,
    IReadOnlyList<string> ResourcePriorities,
    IReadOnlyList<string> ReconsiderWhen);

internal sealed record BotActionRecord(
    long Sequence,
    int TurnBeforeAction,
    TurnPhase PhaseBeforeAction,
    string Action,
    JsonElement SafeDetails,
    BotActionSource Source);

internal sealed record BotMemorySnapshot(
    long Version,
    BotStrategy? Strategy,
    IReadOnlyList<BotActionRecord> RecentActions,
    int? LastStrategyUpdateTurn,
    bool NeedsReplanning,
    string? ReplanningReason);

internal sealed record BotModelDecision(int ActionId, BotStrategy? ProposedStrategy = null);

// JSON returned by the private MCP read tools, not domain objects.
internal sealed record BotDecisionContext(string GameView, string LegalActions, string Memory, BotRoundBudget? RoundBudget = null);

internal static class BotMemoryLimits
{
    internal const int GoalChars = 300;
    internal const int NextSteps = 5;
    internal const int NextStepChars = 200;
    internal const int ResourcePriorities = 4;
    internal const int ResourcePriorityChars = 150;
    internal const int ReconsiderConditions = 4;
    internal const int ReconsiderConditionChars = 200;
    internal const int RecentActions = 20;
    internal const int ActionDetailsChars = 512;
    internal const int SnapshotChars = 6_000;
}
