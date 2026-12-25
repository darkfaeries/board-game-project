using System.Text.Json;

namespace GameServer;

internal static class BotActionDetails
{
    // Only parameters of server-generated options are eligible for the journal.
    // Never use event payloads, players or full domain state here.
    internal static JsonElement Create(string action, object details)
    {
        string[] fields = action switch
        {
            "DiscardResources" => ["RequiredCount"],
            "RespondToTrade" => ["Accept", "OfferedResources", "RequestedResources"],
            "InitialPlacement" => ["NodeCoords"],
            "ChooseEnemy" => ["EnemyType"],
            "ChooseEnemyDestination" => ["HexCoords", "EnemyType"],
            "ChooseStealTarget" => ["TargetPlayerId"],
            "ChooseDesertificationHex" => ["HexCoords", "Terrain"],
            "EndPhase" => ["Phase"],
            "ConvertExplorerToCamp" or "CreateExplorer" => ["NodeCoords"],
            "AdvanceProgress" => ["ProgressType", "TargetLevel"],
            "MoveExplorer" => ["Route", "Cost"],
            "TradeWithBank" => ["Given", "Received"],
            _ => []
        };
        var source = JsonSerializer.SerializeToElement(details, GameMcpDecision.Json);
        var allowed = new Dictionary<string, JsonElement>();
        foreach (var field in fields)
        {
            var name = JsonNamingPolicy.CamelCase.ConvertName(field);
            if (source.TryGetProperty(name, out var value))
                allowed[name] = value.Clone();
        }
        var result = JsonSerializer.SerializeToElement(allowed, GameMcpDecision.Json);
        return result.GetRawText().Length <= BotMemoryLimits.ActionDetailsChars ? result
            : JsonSerializer.SerializeToElement(new { omitted = true });
    }
}
