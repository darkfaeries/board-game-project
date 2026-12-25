using Microsoft.EntityFrameworkCore;

namespace GameServer;

public class UserAchievementsDbContext(DbContextOptions<UserAchievementsDbContext> options) : DbContext(options)
{
    public DbSet<UserAchievement> Achievements { get; set; }

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<UserAchievement>(entity =>
        {
            entity.ToTable("UserAchievements");
            entity.HasKey(achievement => new { achievement.Username, achievement.AchievementCode });
            entity.HasIndex(achievement => achievement.AchievementCode);
        });
    }
}