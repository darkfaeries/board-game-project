namespace GameServer;

public record AchievementDefinition(
    string Code,
    string Title,
    string Description,
    int TargetCount
);