using System.Collections.Concurrent;

namespace GameServer;

public sealed class BotRegistry
{
    private static readonly string[] BotNames = { "Кремень", "Бивень", "Шаман", "Малахит" };
    private static readonly string[] ModelBotNames = { "Стратег", "Оракул", "Тактик", "Провидец" };
    private sealed record RoomBots(GameSession Session, ConcurrentDictionary<Guid, RandomBotAgent> Agents);
    private readonly ConcurrentDictionary<string, RoomBots> _sessions = new();
    private readonly IBotMemoryStore _memory;
    private readonly ILogger<BotRegistry> _logger;
    private readonly bool _memoryEnabled;

    public BotRegistry() : this(new InMemoryBotMemoryStore(), memoryEnabled: false) { }

    internal BotRegistry(IBotMemoryStore memory, ILogger<BotRegistry>? logger = null, bool memoryEnabled = true)
    {
        _memory = memory;
        _memoryEnabled = memoryEnabled;
        _logger = logger ?? Microsoft.Extensions.Logging.Abstractions.NullLogger<BotRegistry>.Instance;
    }

    public Player Add(GameSession session, bool useModel = false)
    {
        lock (session.Gate)
        {
            var state = session.GetGameState();
            if (session.IsRemoved || state.Status != GameStatus.WaitingForPlayers)
                throw new InvalidOperationException("Bots can only join before the game starts.");

            if (_sessions.TryGetValue(session.Code, out var existing) && !ReferenceEquals(existing.Session, session))
                throw new InvalidOperationException("This room code is already registered for another session.");

            if (state.Players.Count >= GameConstants.MaxPlayers)
                throw new InvalidOperationException("The room is full.");

            var names = useModel ? ModelBotNames : BotNames;
            var name = names.FirstOrDefault(candidate =>
                !state.Players.Any(player =>
                    player.Name.Equals(candidate, StringComparison.OrdinalIgnoreCase)))
                ?? throw new InvalidOperationException("No available bot names.");

            // Reserve ownership before joining a player; GetOrAdd's factory must have no side effects.
            var room = _sessions.GetOrAdd(session.Code, _ => new(session, new()));
            if (!ReferenceEquals(room.Session, session))
                throw new InvalidOperationException("This room code is already registered for another session.");
            session.BotsClosed -= CompleteSession;
            session.BotsClosed += CompleteSession;
            session.PlayerLeft -= RemovePlayer;
            session.PlayerLeft += RemovePlayer;

            var color = session.GivePlayerColor() ?? throw new InvalidOperationException("No available colors.");
            var player = new Player(Guid.NewGuid(), name, color) { IsBot = true };
            if (!session.JoinSession(player))
            {
                session.ReturnPlayerColor(color);
                throw new InvalidOperationException("Cannot add bot.");
            }

            room.Agents[player.Id] = new(player.Id, useModel: useModel, useMemory: _memoryEnabled)
            {
                MemoryStore = useModel && _memoryEnabled ? _memory : null
            };
            return player;
        }
    }

    public IEnumerable<KeyValuePair<string, ConcurrentDictionary<Guid, RandomBotAgent>>> Sessions =>
        _sessions.Select(item => new KeyValuePair<string, ConcurrentDictionary<Guid, RandomBotAgent>>(item.Key, item.Value.Agents));
    internal bool IsRegistered(string code, ConcurrentDictionary<Guid, RandomBotAgent> agents) =>
        _sessions.TryGetValue(code, out var current) && ReferenceEquals(current.Agents, agents);

    // Stop automation only. Transient errors must not erase a game's strategy.
    public void Forget(string code) => _sessions.TryRemove(code, out _);

    internal void CompleteSession(GameSession session)
    {
        lock (session.Gate)
        {
            if (_sessions.TryGetValue(session.Code, out var room) && ReferenceEquals(room.Session, session))
                ((ICollection<KeyValuePair<string, RoomBots>>)_sessions).Remove(new(session.Code, room));
            if (!_memoryEnabled) return;
            try { _memory.RemoveSession(session); }
            catch (Exception ex) { WarnMemoryFailure(ex); }
        }
    }

    private void RemovePlayer(GameSession session, Guid playerId)
    {
        lock (session.Gate)
        {
            if (!_sessions.TryGetValue(session.Code, out var room) || !ReferenceEquals(room.Session, session) ||
                !room.Agents.TryRemove(playerId, out var agent)) return;
            if (agent.MemoryStore == null) return;
            try { _memory.RemoveBot(session, playerId); }
            catch (Exception ex) { WarnMemoryFailure(ex); }
        }
    }

    internal void Prune(IGameStore store)
    {
        foreach (var room in _sessions.Values)
        {
            var session = room.Session;
            lock (session.Gate)
            {
                if (!ReferenceEquals(store.GetSession(session.Code), session))
                {
                    session.MarkRemoved();
                    CompleteSession(session);
                    continue;
                }
                if (session.IsRemoved || session.GetGameState().Status == GameStatus.Finished)
                {
                    CompleteSession(session);
                    continue;
                }
                foreach (var id in room.Agents.Keys)
                    if (session.GetGameState().GetPlayer(id) == null)
                        RemovePlayer(session, id);
            }
        }
    }

    private void WarnMemoryFailure(Exception ex) =>
        _logger.LogWarning("Bot memory cleanup failed ({Failure}); automation remains stopped.", ex.GetType().Name);
}
