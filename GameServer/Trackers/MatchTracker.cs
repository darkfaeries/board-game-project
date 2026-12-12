namespace GameServer;

public class MatchTracker
{
    private readonly object _gate = new();
    private readonly Dictionary<Guid, PlayerMatchTracker> _players = new();

    public PlayerMatchTracker ForPlayer(Guid userId)
    {
        lock (_gate)
        {
            if (!_players.TryGetValue(userId, out var tracker))
            {
                tracker = new PlayerMatchTracker();
                _players[userId] = tracker;
            }
            return tracker;
        }
    }

    public IReadOnlyDictionary<Guid, PlayerMatchTrackerSnapshot> SnapshotAndDrain()
    {
        lock (_gate)
        {
            return _players.ToDictionary(
                entry => entry.Key,
                entry => entry.Value.SnapshotAndDrain());
        }
    }

    public IReadOnlyDictionary<Guid, PlayerMatchTrackerSnapshot> Snapshot()
    {
        lock (_gate)
        {
            return _players.ToDictionary(
                entry => entry.Key,
                entry => entry.Value.Snapshot());
        }
    }

    public void Restore(IReadOnlyDictionary<Guid, PlayerMatchTrackerSnapshot> snapshots)
    {
        lock (_gate)
        {
            foreach (var (playerId, snapshot) in snapshots)
                ForPlayer(playerId).Restore(snapshot);
        }
    }

}