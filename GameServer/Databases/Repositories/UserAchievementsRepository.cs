namespace GameServer;

public class UserAchievementsRepository : IRepository<UserAchievement>
{
    private readonly UserAchievementsDbContext _context;

    public UserAchievementsRepository(UserAchievementsDbContext context)
    {
        _context = context;
    }

    public IEnumerable<UserAchievement> GetAll()
    {
        return _context.Achievements.ToList();
    }

    public UserAchievement? Get(string username)
    {
        return _context.Achievements.FirstOrDefault(p => p.Username == username);
    }

    public void Create(UserAchievement item)
    {
        _context.Achievements.Add(item);
        Save();
    }

    public void Update(UserAchievement item)
    {
        _context.Achievements.Update(item);
        Save();
    }

    public void Delete(string username)
    {
        var player = Get(username);
        if (player != null)
        {
            _context.Achievements.Remove(player);
            Save();
        }
    }

    public void Save()
    {
        _context.SaveChanges();
    }

    public void Dispose()
    {
        _context.Dispose();
    }
}