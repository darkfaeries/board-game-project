using System.Text.Json.Serialization;

namespace GameServer;

public class GameSession(ILogger<GameSession> logger, GameState gameState) : Session
{
    [JsonIgnore]
    public object Gate { get; } = new();
    [JsonIgnore]
    public SemaphoreSlim StatsFlushLock { get; } = new(1, 1);
    [JsonIgnore]
    public MatchTracker MatchTracker { get; } = new();
    public bool WinnerRecorded { get; set; }
    public Guid? WinnerPlayerId { get; set; }
    public string Code { get; } = Guid.NewGuid().ToString("N")[..6].ToUpper();
    public string Name
    {
        get => gameState.Name ?? "";
        set => gameState.Name = value;
    }
    internal bool IsRemoved { get; private set; }
    internal Guid OwnerId { get; set; }
    internal bool HasHumanPlayers => gameState.Players.Any(player => !player.IsBot);
    internal bool IsParticipatingOwner(Guid id) => OwnerId == id && gameState.GetPlayer(id) != null;
    internal event Action<GameSession>? BotsClosed;
    internal event Action<GameSession, Guid>? PlayerLeft;

    internal void MarkRemoved()
    {
        lock (Gate)
        {
            if (IsRemoved) return;
            IsRemoved = true;
            BotsClosed?.Invoke(this);
        }
    }

    internal void Finish(Guid? winner = null)
    {
        lock (Gate)
        {
            if (gameState.Status == GameStatus.Finished) return;
            gameState.WinnerPlayerId = winner;
            gameState.Status = GameStatus.Finished;
            BotsClosed?.Invoke(this);
        }
    }

    public bool JoinSession(Player new_player)
    {
        if (gameState.Players.Any(p => p.Name.Equals(new_player.Name, StringComparison.OrdinalIgnoreCase)))
        {
            logger.LogWarning(
                $"Failed to add new player to session {Code}: player {new_player.Name} with username {new_player.Name} already exists"
                );
            return false;
        }

        if (gameState.Players.Any(p => p.Id == new_player.Id))
        {
            logger.LogWarning(
                $"Failed to add new player to session {Code}: player {new_player.Name} with id {new_player.Id} already exists"
                );
            return false;
        }

        gameState.Players.Add(new_player);
        return true;
    }

    public bool LeaveSession(Guid id)
    {
        lock (Gate)
        {
            if (!gameState.Players.Any(p => p.Id == id))
            {
                logger.LogWarning(
                    $"Failed to remove player from session {Code}: player with id {id} doesn`t exists"
                    );
                return false;
            }

            gameState.Players.RemoveAll(p => p.Id == id);
            PlayerLeft?.Invoke(this, id);

            if (gameState.Players.Count == 0)
                gameState.CurrentPlayerId = null;

            return true;
        }
    }

    public void NextPlayer()
    {
        if (gameState.Players.Count == 0) return;

        var index = gameState.Players.FindIndex(p => p.Id == gameState.CurrentPlayerId);
        gameState.CurrentPlayerId = gameState.Players[(index + 1) % gameState.Players.Count].Id;

        if (gameState.CurrentPlayerId == gameState.Players[0].Id)
        {
            gameState.TurnNumber++;
            logger.LogInformation($"Turn {gameState.TurnNumber} started.");
        }
    }

    public TurnPhase NextPhase()
    {
        gameState.Phase = gameState.Phase switch
        {
            TurnPhase.Roll => TurnPhase.Trade,
            TurnPhase.Trade => TurnPhase.Actions,
            TurnPhase.Actions => TurnPhase.Roll,
            _ => throw new InvalidOperationException($"Invalid game phase: {gameState.Phase}")
        };
        return gameState.Phase;
    }

    public int RollDice()
    {
        if (gameState.Phase != TurnPhase.Roll)
        {
            logger.LogWarning($"Cannot roll dice in phase {gameState.Phase}");
            return -1;
        }

        var diceRoll = Random.Shared.Next(1, 7) + Random.Shared.Next(1, 7);
        logger.LogInformation($"Player {gameState.CurrentPlayerId} rolled a {diceRoll}");
        return diceRoll;
    }

    public int RollSetupDice()
    {
        if (gameState.Status != GameStatus.Setup || gameState.Phase != TurnPhase.SetupRoll)
        {
            throw new InvalidOperationException("Setup dice can only be rolled during setup.");
        }

        var diceRoll = Random.Shared.Next(1, 7) + Random.Shared.Next(1, 7);
        logger.LogInformation($"Setup dice roll: {diceRoll}");
        return diceRoll;
    }

    public PlayerColor? GivePlayerColor()
    {
        var availableColor = gameState.AvailableColors.FirstOrDefault(c => c.Value > 0);
        if (availableColor.Value == 0)
        {
            logger.LogWarning($"No available colors to give to player {gameState.CurrentPlayerId}");
            return null;
        }
        gameState.AvailableColors[availableColor.Key] -= 1;
        return availableColor.Key;
    }

    public bool ReturnPlayerColor(PlayerColor color)
    {
        if (gameState.AvailableColors.ContainsKey(color))
            gameState.AvailableColors[color] += 1;

        else
        {
            logger.LogWarning($"Attempted to return an invalid color {color} to the available colors");
            return false;
        }
        return true;
    }

    public bool InitializeSetup()
    {
        if (gameState.Status != GameStatus.WaitingForPlayers)
        {
            logger.LogWarning($"Cannot start game in session {Code}: game is already started");
            return false;
        }
        if (gameState.Players.Count < GameConstants.MinPlayers)
        {
            logger.LogWarning($"Cannot start game in session {Code}: not enough players");
            return false;
        }
        if (gameState.Players.Count > GameConstants.MaxPlayers)
        {
            logger.LogWarning($"Cannot start game in session {Code}: too many players");
            return false;
        }

        var board = gameState.Board;

        if (board.CampPositions.Count != 0 || board.ExplorerPositions.Count != 0 ||
            board.Nodes.Values.Count(node => node.IsStartSpace) < gameState.Players.Count * GameConstants.InitialCampsCount)
        {
            logger.LogWarning($"Cannot start game in session {Code}: board is not ready for setup");
            return false;
        }

        gameState.SetupPlayerOrder = Array.Empty<Guid>();
        gameState.SetupRolls.Clear();
        gameState.LatestSetupRolls.Clear();
        gameState.SetupRollGroups = new List<List<Guid>>
        {
            gameState.Players.Select(player => player.Id).ToList()
        };
        gameState.CompletedSetupPlacementsCount = 0;
        gameState.CurrentPlayerId = null;
        gameState.Status = GameStatus.Setup;
        gameState.Phase = TurnPhase.SetupRoll;
        return true;
    }

    public Player[] GetPlayers() => gameState.Players.ToArray();
    public GameState GetGameState() => gameState;

    public int CalculateVictoryPoints(Guid playerId)
    {
        int victoryPoints = 0;
        var player = gameState.GetPlayer(playerId);
        if (player == null) return 0;
        victoryPoints += player.TribesCollected.Count;
        foreach (ProgressType progressType in Enum.GetValues<ProgressType>())
        {
            if (player.Progress.GetLevel(progressType) == GameConstants.MaxProgressLevel)
            {
                victoryPoints += 1;
            }
        }
        foreach (var counter in player.ExplorationCounters)
        {
            if (counter is AdaptationCounter)
            {
                victoryPoints += 1;
            }
        }

        if (gameState.Victory.ExplorationCardOwnerId == playerId)
        {
            victoryPoints += 2;
        }

        if (gameState.Victory.ExpansionCardOwnerId == playerId)
        {
            victoryPoints += 2;
        }

        return victoryPoints;
    }
}
