using System.Runtime.CompilerServices;
using System.Text.Json;

namespace GameServer;

internal sealed class InMemoryBotMemoryStore : IBotMemoryStore
{
    // Object identity isolates reused room codes. Weak keys do not keep deleted games alive.
    private readonly ConditionalWeakTable<GameSession, RoomMemory> _rooms = new();
    private readonly ILogger<InMemoryBotMemoryStore> _logger;

    public InMemoryBotMemoryStore(ILogger<InMemoryBotMemoryStore>? logger = null) =>
        _logger = logger ?? Microsoft.Extensions.Logging.Abstractions.NullLogger<InMemoryBotMemoryStore>.Instance;

    private sealed class RoomMemory
    {
        internal readonly object Gate = new();
        internal readonly Dictionary<Guid, Entry> Bots = new();
        internal bool Closed;
    }

    private sealed class Entry
    {
        internal long Version;
        internal bool Closed;
        internal long LastSequence;
        internal BotStrategy? Strategy;
        internal readonly List<BotActionRecord> Actions = new();
        internal int? LastStrategyUpdateTurn;
        internal bool NeedsReplanning = true;
        internal string? ReplanningReason = "No strategy has been selected.";
    }

    private static Entry GetEntry(RoomMemory room, Guid playerId)
    {
        if (!room.Bots.TryGetValue(playerId, out var entry))
            room.Bots[playerId] = entry = new();
        return entry;
    }

    public BotMemorySnapshot GetSnapshot(GameSession session, Guid playerId)
    {
        var room = _rooms.GetValue(session, static _ => new RoomMemory());
        lock (room.Gate)
        {
            if (IsClosed(session, room)) return ClosedSnapshot;
            var entry = GetEntry(room, playerId);
            return IsClosed(session, room, entry) ? ClosedSnapshot : Snapshot(entry);
        }
    }

    public bool RecordAction(GameSession session, Guid playerId, BotActionRecord action,
        BotStrategy? proposedStrategy = null, long? expectedVersion = null)
    {
        if (action.Sequence <= 0 || string.IsNullOrWhiteSpace(action.Action) || action.Action.Length > 80 ||
            action.SafeDetails.ValueKind != JsonValueKind.Object ||
            action.SafeDetails.GetRawText().Length > BotMemoryLimits.ActionDetailsChars)
            return false;

        var frozen = BotStrategyValidation.TryFreeze(proposedStrategy);
        var room = _rooms.GetValue(session, static _ => new RoomMemory());
        lock (room.Gate)
        {
            if (IsClosed(session, room)) return false;
            var entry = GetEntry(room, playerId);
            if (IsClosed(session, room, entry) || action.Sequence <= entry.LastSequence)
                return false;
            var acceptStrategy = action.Source == BotActionSource.Model && frozen != null &&
                expectedVersion == entry.Version;
            var strategyStatus = acceptStrategy ? "updated" : action.Source != BotActionSource.Model ? "local-action"
                : proposedStrategy == null ? "missing" : frozen == null ? "invalid" : "version-conflict";
            entry.Actions.Add(action with { SafeDetails = action.SafeDetails.Clone() });
            entry.LastSequence = action.Sequence;
            if (entry.Actions.Count > BotMemoryLimits.RecentActions)
                entry.Actions.RemoveAt(0);
            if (acceptStrategy)
            {
                entry.Strategy = frozen;
                entry.LastStrategyUpdateTurn = action.TurnBeforeAction;
                entry.NeedsReplanning = false;
                entry.ReplanningReason = null;
            }
            else if (action.Source != BotActionSource.Model || expectedVersion != null)
            {
                entry.NeedsReplanning = true;
                entry.ReplanningReason = action.Source switch
                {
                    BotActionSource.Forced => "A mandatory action changed the game state.",
                    BotActionSource.Random => "A local fallback action was executed.",
                    _ => "The model strategy was missing, invalid or based on outdated memory."
                };
            }
            // The action and its proposed strategy commit together, before any MCP reply.
            entry.Version++;
            Trim(entry);
            if (_logger.IsEnabled(LogLevel.Debug))
                _logger.LogDebug("[BOT_MEMORY] Room={RoomCode} Bot={BotId} Version={Version} Source={Source} StrategyStatus={StrategyStatus} JournalCount={JournalCount} MemoryChars={MemoryChars}",
                    session.Code, playerId, entry.Version, action.Source, strategyStatus, entry.Actions.Count,
                    JsonSerializer.Serialize(Snapshot(entry), GameMcpDecision.Json).Length);
            return true;
        }
    }

    public bool TryUpdateStrategy(GameSession session, Guid playerId, long expectedVersion,
        BotStrategy strategy, int turn)
    {
        var frozen = BotStrategyValidation.TryFreeze(strategy);
        if (frozen == null)
            return false;
        var room = _rooms.GetValue(session, static _ => new RoomMemory());
        lock (room.Gate)
        {
            if (IsClosed(session, room)) return false;
            var entry = GetEntry(room, playerId);
            if (IsClosed(session, room, entry) || entry.Version != expectedVersion)
                return false;
            entry.Strategy = frozen;
            entry.LastStrategyUpdateTurn = turn;
            entry.NeedsReplanning = false;
            entry.ReplanningReason = null;
            entry.Version++;
            Trim(entry);
            return true;
        }
    }

    public void MarkNeedsReplanning(GameSession session, Guid playerId)
    {
        var room = _rooms.GetValue(session, static _ => new RoomMemory());
        lock (room.Gate)
        {
            if (IsClosed(session, room)) return;
            var entry = GetEntry(room, playerId);
            if (IsClosed(session, room, entry))
                return;
            entry.NeedsReplanning = true;
            entry.ReplanningReason = "The previous strategy must be checked against the current game state.";
            entry.Version++;
        }
    }

    public void RemoveBot(GameSession session, Guid playerId)
    {
        var room = _rooms.GetValue(session, static _ => new RoomMemory());
        lock (room.Gate)
        {
            var entry = GetEntry(room, playerId);
            entry.Closed = true;
            entry.Strategy = null;
            entry.Actions.Clear();
            entry.LastStrategyUpdateTurn = null;
            entry.Version++;
        }
    }

    public void RemoveSession(GameSession session)
    {
        var room = _rooms.GetValue(session, static _ => new RoomMemory());
        lock (room.Gate)
        {
            // Keep a weakly keyed tombstone: a late writer must not recreate deleted memory.
            room.Closed = true;
            room.Bots.Clear();
        }
    }

    private static readonly BotMemorySnapshot ClosedSnapshot = new(-1, null,
        Array.Empty<BotActionRecord>(), null, true, "This bot or session has been closed.");

    private static bool IsClosed(GameSession session, RoomMemory room, Entry? entry = null) =>
        room.Closed || entry?.Closed == true || session.IsRemoved || session.GetGameState().Status == GameStatus.Finished;

    private static BotMemorySnapshot Snapshot(Entry entry) => new(entry.Version, entry.Strategy,
        Array.AsReadOnly(entry.Actions.ToArray()), entry.LastStrategyUpdateTurn,
        entry.NeedsReplanning, entry.ReplanningReason);

    private static void Trim(Entry entry)
    {
        while (entry.Actions.Count > 0 &&
            JsonSerializer.Serialize(Snapshot(entry), GameMcpDecision.Json).Length > BotMemoryLimits.SnapshotChars)
            entry.Actions.RemoveAt(0);
    }
}
