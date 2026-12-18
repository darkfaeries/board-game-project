using System.Collections.Concurrent;

namespace GameServer;

public sealed class BotRegistry
{
    private static readonly string[] BotNames = { "Кремень", "Бивень", "Шаман", "Малахит" };
    private readonly ConcurrentDictionary<string, ConcurrentDictionary<Guid, RandomBotAgent>> _sessions = new();

    public Player Add(GameSession session)
    {
        lock (session.Gate)
        {
            var state = session.GetGameState();
            if (state.Status != GameStatus.WaitingForPlayers)
                throw new InvalidOperationException("Bots can only join before the game starts.");

            if (state.Players.Count >= GameConstants.MaxPlayers)
                throw new InvalidOperationException("The room is full.");

            var name = BotNames.FirstOrDefault(candidate =>
                !state.Players.Any(player =>
                    player.Name.Equals(candidate, StringComparison.OrdinalIgnoreCase)))
                ?? throw new InvalidOperationException("No available bot names.");

            var color = session.GivePlayerColor() ?? throw new InvalidOperationException("No available colors.");
            var player = new Player(Guid.NewGuid(), name, color);
            if (!session.JoinSession(player))
            {
                session.ReturnPlayerColor(color);
                throw new InvalidOperationException("Cannot add bot.");
            }

            _sessions.GetOrAdd(session.Code, _ => new())[player.Id] = new(player.Id);
            return player;
        }
    }

    public IEnumerable<KeyValuePair<string, ConcurrentDictionary<Guid, RandomBotAgent>>> Sessions => _sessions;
    internal bool IsRegistered(string code, ConcurrentDictionary<Guid, RandomBotAgent> agents) =>
        _sessions.TryGetValue(code, out var current) && ReferenceEquals(current, agents);
    public void Forget(string code) => _sessions.TryRemove(code, out _);
}
