namespace GameServer;

public class UserStats
{
    public string Username { get; set; } = string.Empty;

    public int TotalGames { get; set; }
    public int Wins { get; set; }
    public int Losses { get; set; }

    public int TotalSettlementsBuilt { get; set; }
    public int TotalPathesTraveled { get; set; }
    public int TotalExplorersBuilt { get; set; }
    public int TotalHexesExplored { get; set; }

    public int TotalMeatCollected { get; set; }
    public int TotalFlintCollected { get; set; }
    public int TotalBoneCollected { get; set; }
    public int TotalHidesCollected { get; set; }

    public int TotalTradesCompleted { get; set; }

    public int CurrentWinStreak { get; set; }
    public int FriendsAdded { get; set; }
};