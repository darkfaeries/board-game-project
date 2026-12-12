namespace GameServer;

public class PlayerMatchTracker
{
    private readonly object _gate = new();

    public int HexesExplored { get; private set; }
    public int SettlementsBuilt { get; private set; }
    public int PathesTraveled { get; private set; }
    public int ExplorersBuilt { get; private set; }
    public int TradesCompleted { get; private set; }
    public Dictionary<ResourceType, int> ResourcesGained { get; } = new();

    public void RecordHexExplored()
    {
        lock (_gate)
            HexesExplored++;
    }

    public void RecordPathTraveled(int pathCount = 1)
    {
        lock (_gate)
            PathesTraveled += pathCount;
    }

    public void RecordExplorerBuilt()
    {
        lock (_gate)
            ExplorersBuilt++;
    }

    public void RecordTradeCompleted()
    {
        lock (_gate)
            TradesCompleted++;
    }

    public void RecordResourceGained(ResourceType resourceType, int amount)
    {
        lock (_gate)
            ResourcesGained[resourceType] = ResourcesGained.GetValueOrDefault(resourceType) + amount;
    }

    public void RecordSettlementBuilt()
    {
        lock (_gate)
            SettlementsBuilt++;
    }

    public PlayerMatchTrackerSnapshot SnapshotAndDrain()
    {
        lock (_gate)
        {
            var snapshot = Snapshot();

            HexesExplored = 0;
            SettlementsBuilt = 0;
            PathesTraveled = 0;
            ExplorersBuilt = 0;
            TradesCompleted = 0;
            ResourcesGained.Clear();

            return snapshot;
        }
    }

    public PlayerMatchTrackerSnapshot Snapshot()
    {
        lock (_gate)
        {
            return new PlayerMatchTrackerSnapshot(
                HexesExplored,
                SettlementsBuilt,
                PathesTraveled,
                ExplorersBuilt,
                TradesCompleted,
                new Dictionary<ResourceType, int>(ResourcesGained));
        }
    }

    public void Restore(PlayerMatchTrackerSnapshot snapshot)
    {
        lock (_gate)
        {
            HexesExplored += snapshot.HexesExplored;
            SettlementsBuilt += snapshot.SettlementsBuilt;
            PathesTraveled += snapshot.PathesTraveled;
            ExplorersBuilt += snapshot.ExplorersBuilt;
            TradesCompleted += snapshot.TradesCompleted;

            foreach (var (resource, amount) in snapshot.ResourcesGained)
                ResourcesGained[resource] = ResourcesGained.GetValueOrDefault(resource) + amount;
        }
    }

}

public sealed record PlayerMatchTrackerSnapshot(
    int HexesExplored,
    int SettlementsBuilt,
    int PathesTraveled,
    int ExplorersBuilt,
    int TradesCompleted,
    Dictionary<ResourceType, int> ResourcesGained);