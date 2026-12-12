namespace GameServer;

public class PlayerMatchTracker
{
    public int HexesExplored { get; private set; }
    public int SettlementsBuilt { get; private set; }
    public int PathesTraveled { get; private set; }
    public int TradesCompleted { get; private set; }
    //public int BuiltInCurrentTurn { get; private set; }
    public Dictionary<ResourceType, int> ResourcesGained { get; } = new();

    public void RecordHexExplored() => HexesExplored++;
    public void RecordPathTraveled() => PathesTraveled++;
    public void RecordTradeCompleted() => TradesCompleted++;
    public void RecordResourceGained(ResourceType resourceType, int amount)
    {
        if (ResourcesGained.ContainsKey(resourceType))
            ResourcesGained[resourceType] += amount;
        
        else
            ResourcesGained[resourceType] = amount;
    }

    public void RecordSettlementBuilt()
    {
        SettlementsBuilt++;
        //BuiltInCurrentTurn++;
    }

    //public void OnTurnEnded() => BuiltInCurrentTurn = 0;
}