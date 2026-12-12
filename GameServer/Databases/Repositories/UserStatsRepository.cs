namespace GameServer;

public class UserStatsRepository : IRepository<UserStats>
{
    private readonly UserStatsDbContext _context;

    public UserStatsRepository(UserStatsDbContext context)
    {
        _context = context;
    }

    public IEnumerable<UserStats> GetAll()
    {
        return _context.Stats.ToList();
    }

    public UserStats? Get(string username)
    {
        return _context.Stats.FirstOrDefault(p => p.Username == username);
    }

    public void Create(UserStats item)
    {
        _context.Stats.Add(item);
        Save();
    }

    public void Update(UserStats item)
    {
        _context.Stats.Update(item);
        Save();
    }

    public void Delete(string username)
    {
        var player = Get(username);
        if (player != null)
        {
            _context.Stats.Remove(player);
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