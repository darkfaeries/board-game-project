namespace GameServer;

internal interface IBotMemoryStore
{
    BotMemorySnapshot GetSnapshot(GameSession session, Guid playerId);
    bool RecordAction(GameSession session, Guid playerId, BotActionRecord action,
        BotStrategy? proposedStrategy = null, long? expectedVersion = null);
    bool TryUpdateStrategy(GameSession session, Guid playerId, long expectedVersion,
        BotStrategy strategy, int turn);
    void MarkNeedsReplanning(GameSession session, Guid playerId);
    // Terminal operations: late updates must not recreate this bot/session's memory.
    void RemoveBot(GameSession session, Guid playerId);
    void RemoveSession(GameSession session);
}
