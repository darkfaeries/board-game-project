namespace GameServer;

public class AchievementDefinitionRepository : IRepository<AchievementDefinition>
{
    private readonly AchievementDefinitionDbContext _context;

    public AchievementDefinitionRepository(AchievementDefinitionDbContext context)
    {
        _context = context;
    }

    public IEnumerable<AchievementDefinition> GetAll()
    {
        return _context.Achievements.ToList();
    }

    public AchievementDefinition? Get(string code)
    {
        return _context.Achievements.FirstOrDefault(p => p.Code == code);
    }

    public void Create(AchievementDefinition item)
    {
        _context.Achievements.Add(item);
        Save();
    }

    public void Update(AchievementDefinition item)
    {
        _context.Achievements.Update(item);
        Save();
    }

    public void Delete(string code)
    {
        var achievement = Get(code);
        if (achievement != null)
        {
            _context.Achievements.Remove(achievement);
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