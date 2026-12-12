using Microsoft.EntityFrameworkCore;

namespace GameServer;

public class UserAchievementsDbContext(DbContextOptions<UserAchievementsDbContext> options) : DbContext(options)
{
    public DbSet<UserAchievement> Achievements { get; set; }
}