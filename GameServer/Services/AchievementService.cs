using Microsoft.EntityFrameworkCore;

namespace GameServer;

public sealed record AchievementDto(
    string Username,
    string Code,
    string Title,
    string Description,
    int TargetCount,
    int CurrentCount,
    bool IsUnlocked,
    DateTime? UnlockedAt);

public class AchievementService
{
    private readonly AchievementDefinitionDbContext _definitions;
    private readonly UserAchievementsDbContext _userAchievements;
    private readonly UserStatsDbContext _stats;

    public AchievementService(
        AchievementDefinitionDbContext definitions,
        UserAchievementsDbContext userAchievements,
        UserStatsDbContext stats)
    {
        _definitions = definitions;
        _userAchievements = userAchievements;
        _stats = stats;
    }

    public async Task<IReadOnlyList<AchievementDto>> CheckDuringMatchAsync(
        GameSession session,
        Player player)
    {
        var stats = await _stats.Stats.FindAsync(player.Name);
        var matchStats = session.MatchTracker.ForPlayer(player.Id).Snapshot();
        var newlyUnlocked = new List<AchievementDto>();

        await UpdateProgressAsync(
            player.Name,
            "camps_10",
            (stats?.TotalSettlementsBuilt ?? 0) + matchStats.SettlementsBuilt,
            newlyUnlocked);

        await UpdateProgressAsync(
            player.Name,
            "paths_100",
            (stats?.TotalPathesTraveled ?? 0) + matchStats.PathesTraveled,
            newlyUnlocked);

        await UpdateProgressAsync(
            player.Name,
            "explorers_10",
            (stats?.TotalExplorersBuilt ?? 0) + matchStats.ExplorersBuilt,
            newlyUnlocked);

        var resourcesHeld = Enum.GetValues<ResourceType>()
            .Min(resource => player.Resources.Get(resource));
        await UpdateProgressAsync(
            player.Name,
            "resource_hoarder",
            resourcesHeld,
            newlyUnlocked);

        return newlyUnlocked;
    }

    public async Task<IReadOnlyList<AchievementDto>> FlushMatchStatsAsync(
        GameSession session,
        Guid? winnerId = null)
    {
        await session.StatsFlushLock.WaitAsync();

        IReadOnlyDictionary<Guid, PlayerMatchTrackerSnapshot>? batch = null;
        var recordMatchResult = false;
        try
        {
            var players = session.GetPlayers();
            lock (session.Gate)
            {
                batch = session.MatchTracker.SnapshotAndDrain();
                if (winnerId.HasValue && !session.WinnerRecorded)
                {
                    session.WinnerRecorded = true;
                    session.WinnerPlayerId = winnerId;
                    recordMatchResult = true;
                }
            }

            foreach (var player in players)
            {
                batch.TryGetValue(player.Id, out var delta);
                var hasDelta = delta is not null &&
                    (delta.HexesExplored > 0 ||
                     delta.SettlementsBuilt > 0 ||
                     delta.PathesTraveled > 0 ||
                     delta.ExplorersBuilt > 0 ||
                     delta.TradesCompleted > 0 ||
                     delta.ResourcesGained.Count > 0);

                if (!hasDelta && !recordMatchResult)
                    continue;

                var stats = await _stats.Stats.FindAsync(player.Name);
                if (stats is null)
                {
                    stats = new UserStats { Username = player.Name };
                    _stats.Stats.Add(stats);
                }

                if (delta is not null)
                {
                    stats.TotalSettlementsBuilt += delta.SettlementsBuilt;
                    stats.TotalPathesTraveled += delta.PathesTraveled;
                    stats.TotalExplorersBuilt += delta.ExplorersBuilt;
                    stats.TotalHexesExplored += delta.HexesExplored;
                    stats.TotalTradesCompleted += delta.TradesCompleted;
                    stats.TotalMeatCollected += delta.ResourcesGained.GetValueOrDefault(ResourceType.Meat);
                    stats.TotalFlintCollected += delta.ResourcesGained.GetValueOrDefault(ResourceType.Flint);
                    stats.TotalBoneCollected += delta.ResourcesGained.GetValueOrDefault(ResourceType.Bone);
                    stats.TotalHidesCollected += delta.ResourcesGained.GetValueOrDefault(ResourceType.Hides);
                }

                if (recordMatchResult)
                {
                    stats.TotalGames++;
                    if (player.Id == winnerId)
                    {
                        stats.Wins++;
                        stats.CurrentWinStreak++;
                    }
                    else
                    {
                        stats.Losses++;
                        stats.CurrentWinStreak = 0;
                    }
                }
            }

            await _stats.SaveChangesAsync();
        }
        catch
        {
            if (batch is not null)
            {
                lock (session.Gate)
                {
                    session.MatchTracker.Restore(batch);
                    if (recordMatchResult)
                    {
                        session.WinnerRecorded = false;
                        session.WinnerPlayerId = null;
                    }
                }
            }

            throw;
        }
        finally
        {
            session.StatsFlushLock.Release();
        }

        if (winnerId is not Guid winningPlayerId)
            return Array.Empty<AchievementDto>();

        var winner = session.GetGameState().GetPlayer(winningPlayerId)
            ?? throw new InvalidOperationException("Winner is not part of the session.");
        var winnerStats = await _stats.Stats.FindAsync(winner.Name)
            ?? throw new InvalidOperationException("Winner statistics were not saved.");

        var unlocked = new List<AchievementDto>();
        await UpdateProgressAsync(winner.Name, "wins_1", winnerStats.Wins, unlocked);
        await UpdateProgressAsync(winner.Name, "wins_10", winnerStats.Wins, unlocked);
        await UpdateProgressAsync(winner.Name, "wins_50", winnerStats.Wins, unlocked);
        return unlocked;
    }

    public async Task<IReadOnlyList<AchievementDto>> GetPlayerAchievementsAsync(string username)
    {
        var definitions = await _definitions.Achievements
            .AsNoTracking()
            .OrderBy(achievement => achievement.Code)
            .ToListAsync();
        var progress = await _userAchievements.Achievements
            .AsNoTracking()
            .Where(achievement => achievement.Username == username)
            .ToDictionaryAsync(achievement => achievement.AchievementCode);

        return definitions.Select(definition =>
        {
            progress.TryGetValue(definition.Code, out var userAchievement);
            return new AchievementDto(
                username,
                definition.Code,
                definition.Title,
                definition.Description,
                definition.TargetCount,
                userAchievement?.CurrentCount ?? 0,
                userAchievement?.IsUnlocked ?? false,
                userAchievement?.UnlockedAt);
        }).ToArray();
    }

    private async Task UpdateProgressAsync(
        string username,
        string achievementCode,
        int currentCount,
        ICollection<AchievementDto> newlyUnlocked)
    {
        var definition = await _definitions.Achievements.FindAsync(achievementCode)
            ?? throw new InvalidOperationException($"Achievement definition '{achievementCode}' is missing.");

        var achievement = await _userAchievements.Achievements.FindAsync(username, achievementCode);
        if (achievement?.IsUnlocked == true)
            return;

        achievement ??= new UserAchievement
        {
            Username = username,
            AchievementCode = achievementCode
        };
        var boundedCount = Math.Clamp(currentCount, 0, definition.TargetCount);
        achievement.CurrentCount = achievementCode == "resource_hoarder"
            ? boundedCount
            : Math.Max(achievement.CurrentCount, boundedCount);

        var wasAdded = _userAchievements.Entry(achievement).State == EntityState.Detached;
        if (wasAdded)
            _userAchievements.Achievements.Add(achievement);

        if (currentCount >= definition.TargetCount)
        {
            achievement.IsUnlocked = true;
            achievement.UnlockedAt = DateTime.UtcNow;
        }

        try
        {
            await _userAchievements.SaveChangesAsync();
        }
        catch (DbUpdateException) when (wasAdded)
        {
            _userAchievements.Entry(achievement).State = EntityState.Detached;
            var alreadyUnlocked = await _userAchievements.Achievements
                .AsNoTracking()
                .AnyAsync(existing =>
                    existing.Username == username &&
                    existing.AchievementCode == achievementCode &&
                    existing.IsUnlocked);
            if (alreadyUnlocked)
                return;

            throw;
        }

        if (achievement.IsUnlocked)
        {
            newlyUnlocked.Add(new AchievementDto(
                username,
                definition.Code,
                definition.Title,
                definition.Description,
                definition.TargetCount,
                achievement.CurrentCount,
                true,
                achievement.UnlockedAt));
        }
    }
}
