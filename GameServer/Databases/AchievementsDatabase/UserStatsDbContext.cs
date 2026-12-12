using Microsoft.EntityFrameworkCore;

namespace GameServer;

public class UserStatsDbContext(DbContextOptions<UserStatsDbContext> options) : DbContext(options)
{
    public DbSet<UserStats> Stats { get; set; }
}