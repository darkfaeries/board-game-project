namespace GameServer;

public class MatchTracker
{
    private readonly Dictionary<Guid, PlayerMatchTracker> _players = new();

    public PlayerMatchTracker ForPlayer(Guid userId)
    {
        if (!_players.TryGetValue(userId, out var tracker))
        {
            tracker = new PlayerMatchTracker();
            _players[userId] = tracker;
        }
        return tracker;
    }

    public IReadOnlyDictionary<Guid, PlayerMatchTracker> GetAll() => _players;
}