using System.Collections.Concurrent;

namespace GameServer;

public class GameStore(
    ILogger<GameStore> logger,
    ILogger<GameSession> sessionLogger,
    IBoardFactory boardFactory) : IGameStore
{
    public ConcurrentDictionary<string, GameSession> Sessions { get; private set; } = new();

    public GameSession? GetSession(string code)
    {
        if (Sessions.TryGetValue(code, out var session))
            return session;

        logger.LogWarning($"Session with ID {code} not found.");
        return null;
    }

    public ConcurrentDictionary<string, GameSession> GetSessions() => Sessions;

    public bool AddSession(string code, GameSession new_session)
    {
        if (!Sessions.TryAdd(code, new_session))
        {
            logger.LogWarning($"Session with ID {code} already exists");
            return false;
        }
        return true;
    }

    public bool RemoveSession(string code)
    {
        if (!Sessions.TryGetValue(code, out var session))
        {
            logger.LogWarning($"Session with ID {code} doesn`t exist");
            return false;
        }
        lock (session.Gate)
        {
            if (!((ICollection<KeyValuePair<string, GameSession>>)Sessions).Remove(new(code, session)))
                return false;
            session.MarkRemoved();
            return true;
        }
    }

    public GameSession CreateSession(MapType mapType, int? seed = null)
    {
        var session = new GameSession(
            sessionLogger,
            new GameState(boardFactory.GetBoardState(mapType, seed)));

        if (!Sessions.TryAdd(session.Code, session))
        {
            logger.LogError($"Failed to create session with ID {session.Code}: session already exists.");
            throw new InvalidOperationException($"Session with ID {session.Code} already exists.");
        }

        logger.LogInformation($"Created game session with ID {session.Code}.");
        return session;
    }
}
