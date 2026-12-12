namespace GameServer;

public class UserStats
{
    public string Username { get; set; } = string.Empty;

    public int TotalGames { get; set; }
    public int Wins { get; set; }
    public int Losses { get; set; }

    public int TotalSettlementsBuilt { get; set; }
    public int TotalPathesTraveled { get; set; }

    // public int MeatCollected { get; set; }
    // public int FlintCollected { get; set; }
    // public int BoneCollected { get; set; }
    // public int HideCollected { get; set; }

    public int TotalTradesCompleted { get; set; }

    public int CurrentWinStreak { get; set; }
    public int FriendsAdded { get; set; }
};