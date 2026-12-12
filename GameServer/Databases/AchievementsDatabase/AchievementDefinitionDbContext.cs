using Microsoft.EntityFrameworkCore;

namespace GameServer;

public class AchievementDefinitionDbContext(DbContextOptions<AchievementDefinitionDbContext> options) 
: DbContext(options)
{
    public DbSet<AchievementDefinition> Achievements { get; set; }

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<AchievementDefinition>(entity =>
        {
            entity.HasKey(achievement => achievement.Code);
            entity.HasData(
                new AchievementDefinition("wins_1", "First victory", "Win one game.", 1),
                new AchievementDefinition("wins_10", "Veteran", "Win ten games.", 10),
                new AchievementDefinition("wins_50", "Legend", "Win fifty games.", 50),
                new AchievementDefinition("paths_100", "Long-distance traveller", "Travel one hundred paths.", 100),
                new AchievementDefinition("camps_10", "Builder", "Build ten camps.", 10),
                new AchievementDefinition("explorers_10", "Explorer", "Create ten explorers.", 10),
                new AchievementDefinition(
                    "resource_hoarder",
                    "Well supplied",
                    "Hold at least ten of every resource at once.",
                    10));
        });
    }
}