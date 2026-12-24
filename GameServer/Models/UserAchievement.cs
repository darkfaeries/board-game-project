namespace GameServer;

public class UserAchievement
{
    public string Username { get; set; } = String.Empty;
    public string AchievementCode { get; set; } = null!;

    public int CurrentCount { get; set; }
    public bool IsUnlocked { get; set; }
    public DateTime? UnlockedAt { get; set; }
}