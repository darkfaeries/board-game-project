using Microsoft.EntityFrameworkCore;

namespace GameServer;

public class AchievementDefinitionDbContext(DbContextOptions<AchievementDefinitionDbContext> options) 
: DbContext(options)
{
    public DbSet<AchievementDefinition> Achievements { get; set; }
}