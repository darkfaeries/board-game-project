using Microsoft.AspNetCore.SignalR;
using Microsoft.Extensions.Logging;
using System.Collections.Concurrent;
using System.Security.Claims;
using System.IdentityModel.Tokens.Jwt;

using GameServer;

namespace WebAPI.API;

partial class GameHub : Hub
{
    ILogger<GameHub> _logger;
    private readonly IGameStore _store;
    private readonly ITurnService _turnService;
    private readonly IPlayerService _playerService;
    private readonly ConnectionManager _connectionManager;
    private readonly IGameService _gameService;
	private readonly IFriendService _friendService;
    private readonly IFriendNotifier _friendNotifier;
    private readonly IRepository<User> _userRepository;
	private readonly AchievementService _achievementService;

    public GameHub(
        ILogger<GameHub> logger, IGameStore store, 
        ITurnService turnService, IPlayerService playerService,
        IGameService gameService, ConnectionManager connectionManager,
		    IFriendService friendService, IFriendNotifier friendNotifier,
        IRepository<User> userRepository,
        AchievementService achievementService
        )
    {
        _logger = logger;
        _store = store;
        _turnService = turnService;
        _playerService = playerService;
        _connectionManager = connectionManager;
        _gameService = gameService;
		_friendService = friendService;
        _friendNotifier = friendNotifier;
        _userRepository = userRepository;
        _achievementService = achievementService;
    }

    public override async Task OnConnectedAsync()
    {
        var userId = GetUserIdFromContext();
        bool wasOnlineBefore = _connectionManager.IsOnline(userId);
        
        var claim = Context?.User?.Claims.FirstOrDefault(c => c.Type.StartsWith("IsGuest"));
        string isGuest = claim?.Value ?? "false";

        _connectionManager.AddConnection(Context!.ConnectionId, userId, isGuest);
        await OnFriendsConnectedAsync(userId, !wasOnlineBefore);
        await base.OnConnectedAsync();
    }

    public async Task StartGame(string code)
    {
        var session = _store.GetSession(code);
        if (session == null)
        {
            _logger.LogCritical($"Failed to start game: session with id {code} doesn`t exist");
            throw new HubException("SessionId doesn`t exist");
        }

        var userId = GetUserIdFromContext();
        lock (session.Gate)
        {
            if (!session.IsParticipatingOwner(userId))
                throw new HubException("Only the room owner can start the game.");

            if (!_gameService.StartGame(session))
                throw new HubException("Failed to start game");
        }

        await Clients.Group(code).SendAsync("GameStarted", new
        {
            session.GetGameState().CurrentPlayerId,
            CurrentPhase = session.GetGameState().Phase
        });
    }

    public Task<string> CreateSession() => CreateSessionWithMap(MapType.Classic, null);

    public async Task<string> CreateSessionWithMap(MapType mapType, int? seed)
    {
        if (!Enum.IsDefined(typeof(MapType), mapType))
        {
            _logger.LogError($"Invalid map type: {mapType}");
            throw new HubException("Invalid map type");
        }
        var ownerId = GetUserIdFromContext();
        var session = _store.CreateSession(mapType, seed);
        session.OwnerId = ownerId;

        await Groups.AddToGroupAsync(Context.ConnectionId, session.Code.ToString());
        return session.Code;
    }

    public async Task EndTurn(string code)
    {
        var session = _store.GetSession(code);
        if (session == null)
        {
            _logger.LogCritical($"Failed to join session: session with id {code} doesn`t exist");
            throw new HubException("SessionId doesn`t exist");
        }

        var userId = GetUserIdFromContext();
        var player = session.GetGameState().GetPlayer(userId);

        if (player == null)
        {
            _logger.LogWarning($"Player with user ID {userId} not found in session {code}.");
            throw new HubException("Player not found.");
        }

        var turnResult = _turnService.EndTurn(session, player.Id);

        if (!turnResult.Result)
        {
            _logger.LogCritical($"End turn failed with message {turnResult.Message}");
            throw new HubException($"{turnResult.Message}");
        }

        if (turnResult.NextPlayer == null)
        {
            _logger.LogCritical($"End turn failed: player can`t be null");
            throw new HubException($"End turn failed: player can`t be null");
        }

        await Clients.Group(code).SendAsync("TurnChanged", new
        {
            NextPlayerId = turnResult.NextPlayer.Id,
            NextPlayerUsername = turnResult.NextPlayer.Name
        });
    }

    public BoardLayout GetBoardLayout(string code)
    {
        var state = _store.GetSession(code)?.GetGameState();
        if (state?.GetPlayer(GetUserIdFromContext()) == null)
            throw new HubException("Join the session first.");
        return BoardLayout.FromBoard(state.Board);
    }

    public async Task<int> JoinSession(string code)
    {
        var session = _store.GetSession(code);
        if (session == null)
        {
            _logger.LogCritical($"Failed to join session: session with id {code} doesn`t exist");
            throw new HubException("SessionId doesn`t exist");
        }

        var userId = GetUserIdFromContext();

        var username = Context?.User?.FindFirstValue(ClaimTypes.Name);
        if (string.IsNullOrEmpty(username))
        {
            _logger.LogWarning("Missing username in JWT claims.");
            throw new HubException("Missing username in JWT claims.");
        }

        lock (session.Gate)
        {
            if (session.IsRemoved)
                throw new HubException("Session not found.");
            if (session.GetGameState().Status != GameStatus.WaitingForPlayers)
                throw new HubException("Игра уже началась.");
            var color = session.GivePlayerColor() ?? throw new HubException("No available colors for player");
            if (!session.JoinSession(new Player(userId, username, color)))
            {
                session.ReturnPlayerColor(color);
                throw new HubException("Player already exists");
            }
        }

        await Groups.AddToGroupAsync(Context!.ConnectionId, code);
        await Clients.Group(code).SendAsync("PlayerCountChanged", session.GetPlayers().Count());

        return session.GetPlayers().Count();
    }

    public async Task<int> LeaveSession(string code)
    {
        var session = _store.GetSession(code);
        if (session == null)
        {
            _logger.LogCritical($"Failed to leave session: session with id {code} doesn`t exist");
            throw new HubException("SessionId doesn`t exist");
        }

        var userId = GetUserIdFromContext();
        var count = RemoveRoomMember(session, userId) ?? throw new HubException("Player not found.");

        await Groups.RemoveFromGroupAsync(Context.ConnectionId, code);
        await Clients.Group(code).SendAsync("PlayerCountChanged", count);
        return count;
    }

    private int? RemoveRoomMember(GameSession session, Guid userId)
    {
        lock (session.Gate)
        {
            var state = session.GetGameState();
            var player = state.GetPlayer(userId);
            if (session.IsRemoved || player == null || !session.LeaveSession(userId))
                return null;
            session.ReturnPlayerColor(player.Color);
            if (!session.HasHumanPlayers)
            {
                _store.RemoveSession(session.Code);
                return 0;
            }
            return state.Players.Count;
        }
    }

    public async Task RollSetupDice(string code)
    {
        var session = _store.GetSession(code);
        if (session == null)
            throw new HubException("SessionId doesn`t exist");

        var userId = GetUserIdFromContext();
        var player = session.GetGameState().GetPlayer(userId);

        if (player == null)
        {
            _logger.LogWarning($"Player with user ID {userId} not found in session {code}.");
            throw new HubException("Player not found.");
        }

        SetupDiceResult result;
        try
        {
            result = _gameService.RollSetupDice(session, player.Id);
        }
        catch (GameRuleException ex)
        {
            throw new HubException(ex.Message);
        }

        await Clients.Group(code).SendAsync("SetupDiceRolled", result);
    }

    public async Task RollPhase(string code, Guid playerId)
    {
        var session = _store.GetSession(code);
        if (session == null)
        {
            _logger.LogCritical($"Failed to execute Roll Phase : session with id {code} doesn`t exist");
            throw new HubException("SessionId doesn`t exist");
        }

        int diceRoll;
        ResourceProduction? production = null;
        object? sevenRolled = null;
        lock (session.Gate)
        {
            if (session.GetGameState().PendingExplorerMove != null)
                throw new HubException("Pending Explorer move not finished.");

            if (session.GetGameState().Phase != TurnPhase.Roll)
            {
                _logger.LogCritical($"Failed to execute Roll Phase : player {playerId} cannot roll dice in phase {session.GetGameState().Phase}");
                throw new HubException($"Cannot roll dice in phase {session.GetGameState().Phase}");
            }

            var userId = GetUserIdFromContext();
            var player = session.GetGameState().GetPlayer(userId);

            if (player == null)
            {
                _logger.LogWarning($"Player with user ID {userId} not found in session {code}.");
                throw new HubException("Player not found.");
            }

            EnsureCurrentPlayer(session, player);

            if (playerId != player.Id)
            {
                _logger.LogWarning($"Player {player.Id} supplied another player ID for rolling.");
                throw new HubException("Invalid player ID.");
            }

            diceRoll = session.RollDice();
            if (diceRoll == -1)
            {
                _logger.LogCritical($"Failed to roll dice: player {player.Name} cannot roll dice in phase {session.GetGameState().Phase}");
                throw new HubException($"Cannot roll dice in phase {session.GetGameState().Phase}");
            }

            if (diceRoll == 7)
            {
                _gameService.OnSevenRolled(session);
                sevenRolled = new
                {
                    PlayerId = playerId,
                    DiceRoll = diceRoll,
                    PendingDecisions = session.GetGameState().PendingDecisions
                        .Select(d => new
                        {
                            d.PlayerId,
                            DecisionType = d.GetType().Name,
                            RequiredCount = d is DiscardResourcesDecision discard
                                ? discard.RequiredCount
                                : 0
                        }).ToArray()
                };
            }
            else
                production = _playerService.DistributeHexResources(session, diceRoll);
        }

        if (sevenRolled != null)
            await Clients.Group(code).SendAsync("SevenRolled", sevenRolled);

        await Clients.Group(code).SendAsync("RollPhaseCompleted", new
        {
            PlayerId = playerId,
            DiceRoll = diceRoll,
            Production = production,
        });
        await CheckAndSendAchievementsAsync(session, session.GetPlayers());
    }

    public async Task DiscardResourcesDecision(
        string code, Dictionary<ResourceType, int> selectedResources)
    {
        var session = _store.GetSession(code);
        if (session == null)
        {
            _logger.LogCritical($"Failed to execute Discard Resources : session with id {code} doesn`t exist");
            throw new HubException("SessionId doesn`t exist");
        }

        var userId = GetUserIdFromContext();
        var player = session.GetGameState().GetPlayer(userId);

        if (player == null)
        {
            _logger.LogWarning($"Player with user ID {userId} not found in session {code}.");
            throw new HubException("Player not found.");
        }

        if (session.GetGameState().PendingDecisions.FirstOrDefault(d => d.PlayerId == player.Id) == null)
        {
            _logger.LogWarning($"Player {player.Id} attempted to discard resources without a pending decision.");
            throw new HubException("You do not have a pending decision to discard resources.");
        }

        var result = _gameService.SubmitDiscardResources(session, player.Id, selectedResources);
        if (!result)
        {
            _logger.LogWarning($"Failed to submit discard resources for player {player.Id}.");
            throw new HubException($"Failed to submit discard resources for player {player.Id}.");
        }

        await Clients.Group(code).SendAsync("DiscardResourcesSubmitted", new
        {
            PlayerId = player.Id
        });
        await CheckAndSendAchievementsAsync(session, player);
    }

    public async Task SubmitTradeDecision(
        string code, Guid playerId, Guid tradeId, bool isAccepted
        )
    {
        var session = _store.GetSession(code);
        if (session == null)
        {
            _logger.LogCritical($"Failed to execute Trade Phase : session with id {code} doesn`t exist");
            throw new HubException("SessionId doesn`t exist");
        }

        var userId = GetUserIdFromContext();
        var player = session.GetGameState().GetPlayer(userId);

        if (player == null)
        {
            _logger.LogWarning($"Player with user ID {userId} not found in session {code}.");
            throw new HubException("Player not found.");
        }

        lock (session.Gate)
        {
            var decision = session.GetGameState().PendingDecisions.OfType<TradeDecision>()
                .FirstOrDefault(d => d.TradeId == tradeId && d.TargetPlayerId == player.Id &&
                    d.SourcePlayerId == playerId);
            if (decision == null)
                throw new HubException("You do not have a pending decision to submit a trade.");

            if (!_gameService.SubmitTradeDecision(session, tradeId, isAccepted))
                throw new HubException("Failed to complete trade. Check the available resources.");
        }

        await Clients.Group(code).SendAsync("TradeDecisionSubmitted", new
        {
            SourcePlayerId = playerId,
            TargetPlayerId = player.Id,
            TradeId = tradeId,
            IsAccepted = isAccepted
        });
        if (isAccepted)
        {
            var sourcePlayer = session.GetGameState().GetPlayer(playerId);
            if (sourcePlayer is not null)
                await CheckAndSendAchievementsAsync(session, sourcePlayer, player);
        }
    }

    public async Task TradeWithPlayer(
        string code, Guid targetPlayerId,
        Dictionary<ResourceType, int> offeredResources,
        Dictionary<ResourceType, int> requestedResources
        )
    {
        var session = _store.GetSession(code);
        if (session == null)
        {
            _logger.LogCritical($"Failed to execute Trade Phase : session with id {code} doesn`t exist");
            throw new HubException("SessionId doesn`t exist");
        }

        Player? player;
        Guid tradeId;
        lock (session.Gate)
        {
            if (session.GetGameState().PendingExplorerMove != null)
                throw new HubException("Pending Explorer move not finished.");

            if (session.GetGameState().Phase != TurnPhase.Trade)
            {
                _logger.LogCritical($"Failed to execute Trade Phase : player cannot trade in phase {session.GetGameState().Phase}");
                throw new HubException($"Cannot trade in phase {session.GetGameState().Phase}");
            }
            
            var userId = GetUserIdFromContext();
            player = session.GetGameState().GetPlayer(userId);

            if (player == null)
            {
                _logger.LogWarning($"Player with user ID {userId} not found in session {code}.");
                throw new HubException("Player not found.");
            }
            EnsureCurrentPlayer(session, player);

            if (targetPlayerId == player.Id)
            {
                _logger.LogWarning($"Player {player.Id} attempted to trade with themselves.");
                throw new HubException("You cannot trade with yourself.");
            }

            if (session.GetGameState().GetPlayer(targetPlayerId) == null)
            {
                _logger.LogWarning($"Trade target {targetPlayerId} was not found.");
                throw new HubException("Target player was not found.");
            }

            if (!TradeDecision.HasValidResources(offeredResources, requestedResources))
                throw new HubException("Trade must contain at least one resource with a positive amount.");

            tradeId = _gameService.TradeWithPlayer(
                session, player.Id, targetPlayerId, offeredResources, requestedResources);
        }

        await Clients.Group(code).SendAsync("PlayerTradeRequested", new
        {
            Source = player.Id,
            Target = targetPlayerId,
            Offer = offeredResources,
            Request = requestedResources,
            TradeId = tradeId
        });
    }

    public async Task TradeWithBank(
        string code,
        Dictionary<ResourceType, int> resourcesToGive,
        ResourceType resourceToGet
    )
    {
        var session = _store.GetSession(code);
        if (session == null)
        {
            _logger.LogCritical($"Failed to execute Bank Trade : session with id {code} doesn`t exist");
            throw new HubException("SessionId doesn`t exist");
        }

        if (session.GetGameState().Phase != TurnPhase.Trade)
        {
            _logger.LogCritical($"Failed to execute Bank Trade : player cannot trade in phase {session.GetGameState().Phase}");
            throw new HubException($"Cannot trade in phase {session.GetGameState().Phase}");
        }

        var userId = GetUserIdFromContext();
        var player = session.GetGameState().GetPlayer(userId);

        if (player == null)
        {
            _logger.LogWarning($"Player with user ID {userId} not found in session {code}.");
            throw new HubException("Player not found.");
        }
        EnsureCurrentPlayer(session, player);

        var reward = new Dictionary<ResourceType, int> { { resourceToGet, 1 } };
        try
        {
            _playerService.TradeWithBank(session, player.Id, resourcesToGive, resourceToGet);
        }
        catch (ArgumentException)
        {
            _logger.LogWarning($"Invalid bank trade requested by player {player.Id}.");
            throw new HubException("Invalid bank trade.");
        }
        catch (InvalidOperationException)
        {
            _logger.LogWarning($"Player {player.Id} cannot afford the requested bank trade.");
            throw new HubException("Not enough resources to give to the bank.");
        }

        await Clients.Group(code).SendAsync("BankTradeCompleted", new
        {
            PlayerId = player.Id,
            Given = resourcesToGive,
            Received = reward
        });
        await CheckAndSendAchievementsAsync(session, player);
    }

    public async Task ConvertExplorerToCamp(string code, AxialCoords nodeCoords)
    {
        var session = _store.GetSession(code);
        if (session == null)
        {
            _logger.LogCritical($"Failed to execute Convert Explorer To Camp : session with id {code} doesn`t exist");
            throw new HubException("SessionId doesn`t exist");
        }

        if (session.GetGameState().Phase != TurnPhase.Actions)
        {
            _logger.LogCritical($"Failed to execute Convert Explorer To Camp : player cannot build camp in phase {session.GetGameState().Phase}");
            throw new HubException($"Cannot build camp in phase {session.GetGameState().Phase}");
        }

        var userId = GetUserIdFromContext();
        var player = session.GetGameState().GetPlayer(userId);

        if (player == null)
        {
            _logger.LogWarning($"Player with user ID {userId} not found in session {code}.");
            throw new HubException("Player not found.");
        }
        EnsureCurrentPlayer(session, player);

        try
        {
            _gameService.ConvertExplorerToCamp(session, player.Id, nodeCoords);
        }
        catch (GameRuleException ex)
        {
            throw new HubException(ex.Message);
        }

        await Clients.Group(code).SendAsync("ExplorerConvertedToCamp", new { player.Id, nodeCoords });
        await CheckAndSendAchievementsAsync(session, player);
    }

    public async Task CreateExplorer(string code, AxialCoords nodeCoords)
    {
        var session = _store.GetSession(code);
        if (session == null)
        {
            _logger.LogCritical($"Failed to execute Build Explorer : session with id {code} doesn`t exist");
            throw new HubException("SessionId doesn`t exist");
        }

        if (session.GetGameState().Phase != TurnPhase.Actions)
        {
            _logger.LogCritical($"Failed to execute Build Explorer : player cannot build explorer in phase {session.GetGameState().Phase}");
            throw new HubException($"Cannot build explorer in phase {session.GetGameState().Phase}");
        }

        var userId = GetUserIdFromContext();
        var player = session.GetGameState().GetPlayer(userId);

        if (player == null)
        {
            _logger.LogWarning($"Player with user ID {userId} not found in session {code}.");
            throw new HubException("Player not found.");
        }
        EnsureCurrentPlayer(session, player);

        try
        {
            _gameService.CreateExplorer(session, player.Id, nodeCoords);
        }
        catch (GameRuleException ex)
        {
            throw new HubException(ex.Message);
        }

        await Clients.Group(code).SendAsync("ExplorerCreated", new { player.Id, nodeCoords });
        await CheckAndSendAchievementsAsync(session, player);
    }

    public async Task MoveExplorer(string code, List<AxialCoords> route)
    {
        var session = _store.GetSession(code);
        if (session == null)
        {
            _logger.LogCritical($"Failed to execute Move Explorer : session with id {code} doesn`t exist");
            throw new HubException("SessionId doesn`t exist");
        }

        if (session.GetGameState().Phase != TurnPhase.Actions)
        {
            _logger.LogCritical($"Failed to execute Move Explorer : player cannot move explorer in phase {session.GetGameState().Phase}");
            throw new HubException($"Cannot move explorer in phase {session.GetGameState().Phase}");
        }

        var userId = GetUserIdFromContext();
        var player = session.GetGameState().GetPlayer(userId);

        if (player == null)
        {
            _logger.LogWarning($"Player with user ID {userId} not found in session {code}.");
            throw new HubException("Player not found.");
        }
        EnsureCurrentPlayer(session, player);

        try
        {
            List<AxialCoords> result;
            PendingDecision? decision;
            lock (session.Gate)
            {
                result = _gameService.MoveExplorer(session, player.Id, route);
                decision = session.GetGameState().PendingDecisions.FirstOrDefault(d => d.PlayerId == player.Id);
            }
            await SendExplorerMoveEvents(code, player.Id, result, decision);
            await CheckAndSendAchievementsAsync(session, player);
        }
        catch (GameRuleException ex)
        {
            throw new HubException(ex.Message);
        }
    }

    public Task SubmitChooseEnemy(string code, Guid decisionId, EnemyType enemyType)
        => SubmitExplorationDecision(code, (session, playerId) =>
            (_gameService.SubmitChooseEnemy(session, playerId, decisionId, enemyType), null));

    public Task SubmitChooseEnemyDestination(string code, Guid decisionId, AxialCoords? destination)
        => SubmitExplorationDecision(code, (session, playerId) =>
            _gameService.SubmitChooseEnemyDestination(session, playerId, decisionId, destination));

    public Task SubmitChooseStealTarget(string code, Guid decisionId, Guid? targetPlayerId)
        => SubmitExplorationDecision(code, (session, playerId) =>
            _gameService.SubmitChooseStealTarget(session, playerId, decisionId, targetPlayerId));

    public Task SubmitChooseDesertificationHex(string code, Guid decisionId, AxialCoords? hexCoords)
        => SubmitExplorationDecision(code, (session, playerId) =>
            _gameService.SubmitChooseDesertificationHex(session, playerId, decisionId, hexCoords));

    private async Task SubmitExplorationDecision(
        string code,
        Func<GameSession, Guid, (bool isSuccess, List<AxialCoords>? moveResult)> submit)
    {
        var session = _store.GetSession(code)
            ?? throw new HubException("SessionId doesn`t exist");

        Guid playerId;
        List<AxialCoords>? moveResult;
        PendingDecision? decision;
        try
        {
            lock (session.Gate)
            {
                var userId = GetUserIdFromContext();
                var player = session.GetGameState().GetPlayer(userId);

                if (player == null)
                {
                    _logger.LogWarning($"Player with user ID {userId} not found in session {code}.");
                    throw new HubException("Player not found.");
                }
                EnsureCurrentPlayer(session, player);

                playerId = player.Id;

                var result = submit(session, player.Id);
                if (!result.isSuccess)
                    throw new HubException("Failed to submit decision.");

                moveResult = result.moveResult;
                decision = session.GetGameState().PendingDecisions.FirstOrDefault(d => d.PlayerId == playerId);
            }
        }
        catch (Exception ex) when (ex is GameRuleException or InvalidOperationException)
        {
            throw new HubException(ex.Message);
        }

        await SendExplorerMoveEvents(code, playerId, moveResult, decision);
        await CheckAndSendAchievementsAsync(session, session.GetPlayers());
    }

    private async Task SendExplorerMoveEvents(
        string code, Guid playerId, List<AxialCoords>? moveResult, PendingDecision? decision)
    {
        if (moveResult != null)
            await Clients.Group(code).SendAsync(
                "ExplorerMoved", new { Id = playerId, Route = moveResult });

        if (moveResult == null)
            await Clients.Group(code).SendAsync("ExplorationChanged", playerId);

        if (decision != null)
            await Clients.Group(code).SendAsync("DesicionRequired", (object)decision);
    }

    public async Task AdvanceProgress(string code, ProgressType progressType)
    {
        var session = _store.GetSession(code);
        if (session == null)
        {
            _logger.LogCritical($"Failed to execute Advance Progress : session with id {code} doesn`t exist");
            throw new HubException("SessionId doesn`t exist");
        }

        if (session.GetGameState().Phase != TurnPhase.Actions)
        {
            _logger.LogCritical($"Failed to execute Advance Progress : player cannot advance progress in phase {session.GetGameState().Phase}");
            throw new HubException($"Cannot advance progress in phase {session.GetGameState().Phase}");
        }

        var userId = GetUserIdFromContext();
        var player = session.GetGameState().GetPlayer(userId);

        if (player == null)
        {
            _logger.LogWarning($"Player with user ID {userId} not found in session {code}.");
            throw new HubException("Player not found.");
        }
        EnsureCurrentPlayer(session, player);

        var result = _playerService.AdvanceProgress(session, player.Id, progressType);
        if (!result.IsSuccess) throw new HubException(result.ErrorMessage);

        await Clients.Group(code).SendAsync("ProgressAdvanced", new { player.Id, progressType });
        await CheckAndSendAchievementsAsync(session, player);
    }

    public async Task CheckWinner(string code)
    {
        var session = _store.GetSession(code);
        if (session == null)
        {
            _logger.LogCritical($"Failed to execute Check Winner : session with id {code} doesn`t exist");
            throw new HubException("SessionId doesn`t exist");
        }

        var userId = GetUserIdFromContext();
        var player = session.GetGameState().GetPlayer(userId);

        if (player == null)
        {
            _logger.LogWarning($"Player with user ID {userId} not found in session {code}.");
            throw new HubException("Player not found.");
        }

        if (session.WinnerRecorded && session.WinnerPlayerId is Guid recordedWinnerId)
        {
            var unlockedAfterRetry = await _achievementService.FlushMatchStatsAsync(
                session,
                recordedWinnerId);
            await SendAchievementNotificationsAsync(code, unlockedAfterRetry);
            await Clients.Group(code).SendAsync("WinnerChecked", new { Id = recordedWinnerId });
            return;
        }

        EnsureCurrentPlayer(session, player);

        var isWinner = _playerService.CheckWinCondition(session, player.Id);

        var newlyUnlocked = await _achievementService.FlushMatchStatsAsync(
            session,
            isWinner ? player.Id : null);
        await SendAchievementNotificationsAsync(code, newlyUnlocked);

        if (isWinner)
        {
            await Clients.Group(code).SendAsync("WinnerChecked", new { player.Id });
        }
    }

    public async Task ReconnectToSession(string code)
    {
        var userId = GetUserIdFromContext();
        var session = _store.GetSession(code);

        if (session == null)
        {
            throw new HubException("Session not found.");
        }

        var player = session.GetGameState().GetPlayer(userId);
        if (player == null)
        {
            throw new HubException("Player not found in this session.");
        }

        var claim = Context?.User?.Claims.FirstOrDefault(c => c.Type.StartsWith("IsGuest"));
        string isGuest = claim?.Value ?? "false";

        _connectionManager.AddConnection(Context!.ConnectionId, userId, isGuest);

        await Groups.AddToGroupAsync(Context.ConnectionId, code);
        await Clients.Group(code).SendAsync("PlayerReconnected", userId);
    }

    public override async Task OnDisconnectedAsync(Exception? exception)
    {
        var userId = _connectionManager.RemoveConnection(Context.ConnectionId);
        if (userId != null)
        {
            bool isStillOnline = _connectionManager.IsOnline(userId.Value);
            if (!isStillOnline)
            {
                await OnFriendsDisconnectedAsync(userId.Value);
            }
            foreach (var (code, session) in _store.GetSessions())
            {
                var player = session.GetGameState().GetPlayer(userId.Value);
                if (player == null) continue;

                var cts = new CancellationTokenSource();
                _connectionManager.SetDisconnectTimer(userId.Value, cts);

                _ = Task.Run(async () =>
                {
                    try
                    {
                        await Task.Delay(TimeSpan.FromSeconds(15), cts.Token);

                        if (_connectionManager.IsOnline(userId.Value)) return;
                        var count = RemoveRoomMember(session, player.Id);
                        if (count == null) return;
                        await Clients.Group(code).SendAsync("PlayerCountChanged", count.Value);
                        if (_connectionManager.IsUserGuest(userId.Value))
                        {
                            var guestUser = _userRepository.GetAll().FirstOrDefault(u => u.Id == userId);
                            if (guestUser != null)
                            {
                                _userRepository.Delete(guestUser.Username);
                            }
                        }
                        
                    }
                    catch (TaskCanceledException)
                    {
                        // Игрок успел переподключиться, таймер отменен
                    }
                }, cts.Token);
            }
        }

        await base.OnDisconnectedAsync(exception);
    }

    private void EnsureCurrentPlayer(GameSession session, Player player)
    {
        if (session.WinnerRecorded)
            throw new HubException("The game has already ended.");

        if (session.GetGameState().CurrentPlayerId != player.Id)
        {
            _logger.LogWarning(
                $"Player {player.Id} attempted an action out of turn in session {session.Code}.");
            throw new HubException("It is not your turn.");
        }
    }
    
    public async Task SubmitInitialPlacement(string code, AxialCoords nodeCoords)
    {
        var session = _store.GetSession(code);
        if (session == null)
        {
            _logger.LogCritical($"Failed to submit initial placement : session with id {code} doesn`t exist");
            throw new HubException("SessionId doesn`t exist");
        }

        var userId = GetUserIdFromContext();
        var player = session.GetGameState().GetPlayer(userId)
                     ?? throw new HubException("Player not found");
        EnsureCurrentPlayer(session, player);

        var result = _gameService.SubmitInitialPlacement(session, player.Id, nodeCoords);
        if (!result)
        {
            _logger.LogWarning($"Failed initial placement for player {player.Id}.");
            throw new HubException("Failed to submit initial placement.");
        }

        var state = session.GetGameState();

        await Clients.Group(code).SendAsync("InitialPlacementSubmitted", new
        {
            PlayerId = player.Id,
            NodeCoords = nodeCoords,
            NextPlayerId = state.CurrentPlayerId,
            Status = state.Status,
            Phase = state.Phase
        });
        await CheckAndSendAchievementsAsync(session, player);
    }

    private async Task CheckAndSendAchievementsAsync(GameSession session, params Player[] players)
    {
        var unlocked = new List<AchievementDto>();
        foreach (var player in players.DistinctBy(player => player.Id))
            unlocked.AddRange(await _achievementService.CheckDuringMatchAsync(session, player));

        await SendAchievementNotificationsAsync(session.Code, unlocked);
    }

    private async Task SendAchievementNotificationsAsync(
        string code,
        IEnumerable<AchievementDto> achievements)
    {
        foreach (var achievement in achievements)
            await Clients.Group(code).SendAsync("AchievementUnlocked", achievement);
    }

    private Guid GetUserIdFromContext()
    {
        var userIdString = Context?.User?.FindFirstValue(ClaimTypes.NameIdentifier)
                           ?? Context?.User?.FindFirstValue(JwtRegisteredClaimNames.Sub);
        if (Guid.TryParse(userIdString, out var userId))
        {
            return userId;
        }
        else
        {
            _logger.LogWarning("Invalid or missing user ID in JWT claims.");
            throw new HubException("Invalid or missing user ID in JWT claims.");
        }
    }
}
