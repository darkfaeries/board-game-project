using System.Text.Json;
using System.Text.Json.Serialization;

namespace GameServer;

public sealed record BotEvent(string Name, object Payload);

public sealed class RandomBotAgent(Guid playerId, Random? random = null)
{
    private readonly Random _random = random ?? Random.Shared;
    private int? _rolledTurn;
    private static readonly JsonSerializerOptions LogJsonOptions = new()
    {
        Converters = { new JsonStringEnumConverter() }
    };
    public Guid PlayerId { get; } = playerId;

    public IReadOnlyList<BotEvent> Step(
        GameSession session, IGameService game, IPlayerService players, ITurnService turns,
        ILogger<RandomBotAgent>? logger = null)
    {
        lock (session.Gate)
        {
            var events = new List<BotEvent>();
            var state = session.GetGameState();
            var player = state.GetPlayer(PlayerId);
            if (player == null || state.Status == GameStatus.WaitingForPlayers)
                return events;

            void LogAction(string action, object details) => logger?.LogInformation(
                "[BOT][{BotName}][{BotId}] Room={RoomCode} Turn={TurnNumber} Phase={Phase} Selected={BotAction} Details={Details}",
                player.Name, PlayerId, session.Code, state.TurnNumber, state.Phase, action,
                JsonSerializer.Serialize(details, LogJsonOptions));

            void Emit(string name, object payload) => events.Add(new(name, payload));

            void EndPhase()
            {
                LogAction("EndPhase", new { Phase = state.Phase });

                var result = turns.EndTurn(session, PlayerId);
                if (!result.Result)
                    throw new InvalidOperationException(result.Message);

                _rolledTurn = null;
                Emit("TurnChanged", new {
                    NextPlayerId = result.NextPlayer!.Id,
                    NextPlayerUsername = result.NextPlayer.Name
                    });
            }

            void MoveEvents(List<AxialCoords>? route)
            {
                if (route != null)
                    Emit("ExplorerMoved", new { Id = PlayerId, Route = route });
                else
                    Emit("ExplorationChanged", PlayerId);

                var next = state.PendingDecisions.FirstOrDefault(d => d.PlayerId == PlayerId);
                if (next != null)
                    Emit("DesicionRequired", next);
            }

            var discard = state.PendingDecisions
                .OfType<DiscardResourcesDecision>()
                .FirstOrDefault(d => d.PlayerId == PlayerId);

            if (discard != null)
            {
                var inventory = player.Resources.Resources.ToDictionary();
                var selected = new Dictionary<ResourceType, int>();
                for (var i = 0; i < discard.RequiredCount; i++)
                {
                    var ticket = _random.Next(inventory.Values.Sum());
                    foreach (var (resource, count) in inventory)
                    {
                        if (ticket < count)
                        {
                            selected[resource] = selected.GetValueOrDefault(resource) + 1;
                            inventory[resource]--;
                            break;
                        }
                        ticket -= count;
                    }
                }

                LogAction("TryDiscardResources", new { discard.RequiredCount, Resources = selected });

                if (!game.SubmitDiscardResources(session, PlayerId, selected))
                    throw new InvalidOperationException("Bot discard rejected.");

                Emit("DiscardResourcesSubmitted", new { PlayerId });
                return events;
            }

            var trade = state.PendingDecisions
                .OfType<TradeDecision>()
                .FirstOrDefault(d => d.TargetPlayerId == PlayerId);

            if (trade != null)
            {
                var source = state.GetPlayer(trade.SourcePlayerId);

                bool accept = TradeDecision.HasValidResources(trade.OfferedResources, trade.RequestedResources) &&
                    source != null && source.Resources.CanAfford(trade.OfferedResources) &&
                    player.Resources.CanAfford(trade.RequestedResources) &&
                    (trade.RequestedResources.Count == 0 ||
                        (trade.OfferedResources.Count > 0 && _random.Next(2) == 0));

                LogAction("RespondToTrade", new {
                    trade.TradeId,
                    trade.SourcePlayerId,
                    IsAccepted = accept,
                    trade.OfferedResources,
                    trade.RequestedResources });

                if (!game.SubmitTradeDecision(session, trade.TradeId, accept))
                    throw new InvalidOperationException("Bot trade response rejected.");

                Emit("TradeDecisionSubmitted", new {
                    SourcePlayerId = trade.SourcePlayerId,
                    TargetPlayerId = PlayerId,
                    trade.TradeId,
                    IsAccepted = accept });

                return events;
            }

            if (state.Status == GameStatus.Setup && state.Phase == TurnPhase.SetupRoll)
            {
                if (state.PlayersToRollSetupDice.Contains(PlayerId))
                {
                    var result = game.RollSetupDice(session, PlayerId);
                    LogAction("RollSetupDice", new { result.DiceRoll });
                    Emit("SetupDiceRolled", result);
                }
                return events;
            }

            if (state.CurrentPlayerId != PlayerId)
                return events;

            if (state.Status == GameStatus.Setup)
            {
                var nodes = state.Board.Nodes.Values
                    .Where(n => n.IsStartSpace && !state.Board.IsOccupied(n.Coords))
                    .ToArray();

                var node = Pick(nodes).Coords;

                LogAction("TryInitialPlacement", new { NodeCoords = node });

                if (!game.SubmitInitialPlacement(session, PlayerId, node))
                    throw new InvalidOperationException("Bot initial placement rejected.");

                Emit("InitialPlacementSubmitted", new { PlayerId, NodeCoords = node,
                    NextPlayerId = state.CurrentPlayerId, state.Status, state.Phase });

                return events;
            }
             //TODO
            if (state.Status != GameStatus.Playing)
                return events;

            var decision = state.PendingDecisions.FirstOrDefault();
            if (decision is ExplorationDecision && decision.PlayerId == PlayerId)
            {
                (bool isSuccess, List<AxialCoords>? moveResult) result;
                switch (decision)
                {
                    case ChooseEnemyDecision enemy:
                        var enemies = Enum.GetValues<EnemyType>()
                            .Where(type => EnemyDestinations(state.Board, type).Any())
                            .ToArray();

                        var enemyType = Pick(enemies);

                        LogAction("TryChooseEnemy", new { DecisionId = enemy.Id, EnemyType = enemyType });
                        result = (game.SubmitChooseEnemy(session, PlayerId, enemy.Id, enemyType), null);
                        break;
                    case ChooseEnemyDestinationDecision destination:
                        var enemyDestination = Pick(EnemyDestinations(state.Board, destination.EnemyType).ToArray());

                        LogAction("TryChooseEnemyDestination", new {
                            DecisionId = destination.Id,
                            destination.EnemyType,
                            Destination = enemyDestination });

                        result = game.SubmitChooseEnemyDestination(session, PlayerId, destination.Id,
                            enemyDestination);
                        break;
                    case ChooseStealTargetDecision steal:
                        var targets = steal.EligiblePlayerIds
                            .Select(id => (Guid?)id)
                            .Append(null)
                            .ToArray();

                        var target = Pick(targets);

                        LogAction("TryChooseStealTarget", new {
                            DecisionId = steal.Id,
                            TargetPlayerId = target });

                        result = game.SubmitChooseStealTarget(session, PlayerId, steal.Id, target);
                        break;
                    case ChooseDesertificationHexDecision desert:
                        var hexes = state.Board.Hexes.Values
                            .Where(h => h.Region == Region.Africa &&
                                h.Terrain == desert.Terrain &&
                                !h.IsDesertified)
                            .Select(h => h.Coords)
                            .ToArray();

                        var desertHex = Pick(hexes);

                        LogAction("TryChooseDesertificationHex", new {
                            DecisionId = desert.Id,
                            desert.Terrain,
                            HexCoords = desertHex });

                        result = game.SubmitChooseDesertificationHex(session, PlayerId, desert.Id, desertHex);
                        break;
                    default: throw new InvalidOperationException($"Unsupported bot decision: {decision.GetType().Name}");
                }

                if (!result.isSuccess)
                    throw new InvalidOperationException("Bot exploration decision rejected.");

                MoveEvents(result.moveResult);
            }
            else if (state.PendingDecisions.Count > 0 || state.PendingExplorerMove != null)
                return events;
            else if (state.Phase == TurnPhase.Roll)
            {
                if (_rolledTurn == state.TurnNumber)
                    EndPhase();
                else
                {
                    LogAction("RollDice", new { });

                    var roll = session.RollDice();

                    logger?.LogInformation("[BOT][{BotName}][{BotId}] Room={RoomCode} DiceRoll={DiceRoll}",
                        player.Name, PlayerId, session.Code, roll);

                    _rolledTurn = state.TurnNumber;

                    ResourceProduction? production = null;
                    if (roll == 7)
                    {
                        game.OnSevenRolled(session);
                        Emit("SevenRolled", new { PlayerId, DiceRoll = roll,
                            PendingDecisions = state.PendingDecisions.Select(d => new { d.PlayerId,
                                DecisionType = d.GetType().Name,
                                RequiredCount = d is DiscardResourcesDecision item ? item.RequiredCount : 0 }).ToArray() });
                    }
                    else production = players.DistributeHexResources(session, roll);
                    Emit("RollPhaseCompleted", new { PlayerId, DiceRoll = roll, Production = production });
                }
            }
            else
            {
                var actions = new List<Action> { EndPhase };
                if (state.Phase == TurnPhase.Actions)
                {
                    var board = state.Board;
                    if (players.CanBuildCamp(player))
                        foreach (var node in board.Nodes.Values.Where(n => n.HasTribeCounter && n.Tribe != null &&
                            board.ExplorerPositions.GetValueOrDefault(n.Coords) == PlayerId))
                            actions.Add(() => {
                                LogAction("ConvertExplorerToCamp", new { NodeCoords = node.Coords });

                                game.ConvertExplorerToCamp(session, PlayerId, node.Coords);

                                Emit("ExplorerConvertedToCamp", new {
                                    Id = PlayerId,
                                    NodeCoords = node.Coords });
                            });

                    if (players.CanCreateExplorer(player) &&
                        board.ExplorerPositions.Values.Count(id => id == PlayerId) < GameConstants.MaxExplorers)
                        foreach (var node in board.Nodes.Values.Where(n => !board.IsOccupied(n.Coords) &&
                            n.Coords.NodeGetNodeNeighbors().Any(c => board.CampPositions.GetValueOrDefault(c) == PlayerId)))
                            actions.Add(() => {
                                LogAction("CreateExplorer", new { NodeCoords = node.Coords });

                                game.CreateExplorer(session, PlayerId, node.Coords);

                                Emit("ExplorerCreated", new { Id = PlayerId, NodeCoords = node.Coords });
                            });

                    foreach (var progress in Enum.GetValues<ProgressType>())
                    {
                        var level = player.Progress.GetLevel(progress);
                        if (level < GameConstants.MaxProgressLevel &&
                            player.Resources.CanAfford(GameCosts.AdvanceLevelCost(level + 1)))
                            actions.Add(() => {
                                LogAction("AdvanceProgress", new {
                                    ProgressType = progress,
                                    TargetLevel = level + 1 });

                                var result = players.AdvanceProgress(session, PlayerId, progress);
                                if (!result.IsSuccess)
                                    throw new InvalidOperationException(result.ErrorMessage);

                                Emit("ProgressAdvanced", new { Id = PlayerId, ProgressType = progress }); });
                    }

                    foreach (var route in GetRoutes(state, player, players))
                        actions.Add(() => {
                            LogAction("MoveExplorer", new { Route = route,

                            Cost = players.CalculateMoveCost(player, route.Count - 1) });

                            MoveEvents(game.MoveExplorer(session, PlayerId, route)); });
                }
                else if (state.Phase == TurnPhase.Trade)
                {
                    var resources = player.Resources.Resources
                        .Where(r => r.Value > 0)
                        .Select(r => r.Key)
                        .ToArray();

                    for (var a = 0; a < resources.Length; a++)
                    for (var b = a + 1; b < resources.Length; b++)
                    for (var c = b + 1; c < resources.Length; c++)
                    {
                        var give = new Dictionary<ResourceType, int> {
                            [resources[a]] = 1,
                            [resources[b]] = 1,
                            [resources[c]] = 1 };

                        foreach (var receive in Enum.GetValues<ResourceType>())
                            actions.Add(() => {
                                LogAction("TradeWithBank", new { Given = give, Received = receive });

                                players.TradeWithBank(session, PlayerId, give, receive);

                                Emit("BankTradeCompleted", new {
                                    PlayerId,
                                    Given = give,
                                    Received = new Dictionary<ResourceType, int> { [receive] = 1 } }); });
                    }
                }

                Pick(actions.ToArray())();
            }

            if (state.CurrentPlayerId == PlayerId && players.CheckWinCondition(session, PlayerId))
                Emit("WinnerChecked", new { Id = PlayerId });

            return events;
        }
    }

    private T Pick<T>(T[] items) => items.Length > 0 ? items[_random.Next(items.Length)]
        : throw new InvalidOperationException("No legal choices for bot.");

    private static IEnumerable<AxialCoords> EnemyDestinations(BoardState board, EnemyType type) =>
        board.Hexes.Values.Where(h => type == EnemyType.Neanderthal
            ? (h.Region is Region.Africa or Region.Eurasia) && !Equals(h.Coords, board.NeanderthalPosition)
            : (h.Region is Region.America or Region.Australia) && !Equals(h.Coords, board.SabertoothTigerPosition))
        .Select(h => h.Coords);

    public static IEnumerable<List<AxialCoords>> GetRoutes(GameState state, Player player, IPlayerService players)
    {
        var board = state.Board;
        foreach (var start in board.ExplorerPositions.Where(p => p.Value == player.Id).Select(p => p.Key))
        {
            var visited = new HashSet<AxialCoords> { start };
            var queue = new Queue<List<AxialCoords>>();
            queue.Enqueue(new() { start });
            while (queue.TryDequeue(out var route))
            {
                foreach (var next in route[^1].NodeGetNodeNeighbors())
                {
                    var path = new Path(route[^1], next);
                    if (visited.Contains(next) ||
                        !board.Nodes.ContainsKey(next) ||
                        board.BlockedPaths.Contains(path))
                        continue;

                    if (board.ExplorationPaths.TryGetValue(path, out var exploration) &&
                        !players.MeetsTravelRequirements(player, exploration.ClothingRequirement, exploration.ShelterRequirement))
                        continue;

                    if (!players.CanAfford(player, players.CalculateMoveCost(player, route.Count)))
                        continue;

                    visited.Add(next);
                    var extended = new List<AxialCoords>(route) { next };
                    queue.Enqueue(extended);

                    if (!board.IsOccupied(next))
                        yield return extended;
                }
            }
        }
    }
}
