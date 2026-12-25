using System.Text.Json;
using System.Text.Json.Serialization;

namespace GameServer;

public sealed record BotEvent(string Name, object Payload);

internal sealed record BotOption(string Action, object Details, Action Apply);
internal sealed record BotChoice(int Id, string Action, object Details);
internal sealed record BotPlan(string Revision, object View, IReadOnlyList<BotChoice> Choices,
    BotMemorySnapshot? Memory = null, BotRoundBudget? RoundBudget = null);
internal sealed record BotStep(bool Applied, IReadOnlyList<BotEvent> Events, BotActionRecord? ExecutedAction = null);

public sealed class RandomBotAgent(Guid playerId, Random? random = null, bool useModel = false, bool useMemory = true)
{
    private readonly Random _random = random ?? Random.Shared;
    private int? _rolledTurn;
    private static readonly JsonSerializerOptions LogJsonOptions = new()
    {
        Converters = { new JsonStringEnumConverter() }
    };
    public Guid PlayerId { get; } = playerId;
    internal bool UsesModel { get; } = useModel;
    internal IBotMemoryStore? MemoryStore { get; init; } = useModel && useMemory ? new InMemoryBotMemoryStore() : null;
    private long _actionSequence;
    private bool _memoryNeedsRepair;
    private BotRoundBudget? _roundBudget;

    internal BotPlan? Preview(GameSession session, IGameService game, IPlayerService players, ITurnService turns,
        ILogger<RandomBotAgent>? logger = null)
    {
        lock (session.Gate)
        {
            var step = Prepare(session, game, players, turns);
            if (step is not { Options.Count: > 0 }) return null;
            var round = session.GetGameState().TurnNumber;
            if (_roundBudget?.Round != round)
                _roundBudget = new(round);
            return MakePlan(session, step, true, logger) with { RoundBudget = _roundBudget };
        }
    }

    internal BotStep Apply(GameSession session, IGameService game, IPlayerService players, ITurnService turns,
        BotPlan? plan, int? id, ILogger<RandomBotAgent>? logger, BotModelDecision? decision = null)
    {
        lock (session.Gate)
        {
            var step = Prepare(session, game, players, turns, logger);
            if (step is not { Options.Count: > 0 })
                return new(false, Array.Empty<BotEvent>());
            if (plan != null && !string.Equals(MakePlan(session, step, false).Revision, plan.Revision, StringComparison.Ordinal))
                return new(false, Array.Empty<BotEvent>());
            if (id is int choice && (choice < 1 || choice > step.Options.Count))
                return new(false, Array.Empty<BotEvent>());
            if (decision != null && (plan == null || decision.ActionId != id))
                return new(false, Array.Empty<BotEvent>());
            var option = id is int selected ? step.Options[selected - 1] : Pick(step.Options.ToArray());
            var state = session.GetGameState();
            var turnBeforeAction = state.TurnNumber;
            var phaseBeforeAction = state.Phase;
            var details = UsesModel && MemoryStore != null ? SafeActionDetails(option, logger) : default;
            var source = step.Options.Count == 1 ? BotActionSource.Forced
                : plan != null && id != null ? BotActionSource.Model : BotActionSource.Random;
            option.Apply();
            _actionSequence++;
            step.AfterAction();
            BotActionRecord? executed = null;
            if (UsesModel && MemoryStore != null)
            {
                executed = new(_actionSequence, turnBeforeAction, phaseBeforeAction, option.Action, details, source);
                // Commit before MCP replies or event publication, both of which may fail.
                try
                {
                    if (MemoryStore?.RecordAction(session, PlayerId, executed, decision?.ProposedStrategy,
                        decision != null ? plan?.Memory?.Version : null) == false)
                        _memoryNeedsRepair = true;
                }
                catch (Exception ex)
                {
                    // The game action is already committed. Never let a memory failure trigger a second action.
                    _memoryNeedsRepair = true;
                    WarnMemoryFailure(logger, ex);
                }
            }
            return new(true, step.Events, executed);
        }
    }

    private BotPlan MakePlan(GameSession session, PreparedStep step, bool includeMemory,
        ILogger<RandomBotAgent>? logger = null)
    {
        var choices = step.Options.Select((o, index) => new BotChoice(index + 1, o.Action, o.Details)).ToArray();
        var state = session.GetGameState();
        var view = BotPlayerView.Create(state, PlayerId);
        var body = JsonSerializer.SerializeToUtf8Bytes(new
        {
            session.Code, _actionSequence, state.CurrentPlayerId, state.TurnNumber, state.Status, state.Phase,
            PendingIds = state.PendingDecisions.Select(d => d.Id).ToArray(),
            View = view, Choices = choices
        }, LogJsonOptions);
        var revision = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(body));
        // Memory is advisory. Its version must not invalidate an otherwise legal game action.
        return new(revision, view, choices, UsesModel && MemoryStore != null && includeMemory ? ReadMemory(session, logger) : null);
    }

    private BotMemorySnapshot? ReadMemory(GameSession session, ILogger<RandomBotAgent>? logger)
    {
        try
        {
            if (_memoryNeedsRepair)
                MemoryStore?.MarkNeedsReplanning(session, PlayerId);
            var snapshot = MemoryStore?.GetSnapshot(session, PlayerId);
            _memoryNeedsRepair = false;
            return snapshot;
        }
        catch (Exception ex)
        {
            _memoryNeedsRepair = true;
            WarnMemoryFailure(logger, ex);
            return null;
        }
    }

    private JsonElement SafeActionDetails(BotOption option, ILogger<RandomBotAgent>? logger)
    {
        try { return BotActionDetails.Create(option.Action, option.Details); }
        catch (Exception ex)
        {
            _memoryNeedsRepair = true;
            WarnMemoryFailure(logger, ex);
            return JsonSerializer.SerializeToElement(new { omitted = true });
        }
    }

    private static void WarnMemoryFailure(ILogger<RandomBotAgent>? logger, Exception ex) =>
        logger?.LogWarning("Bot memory unavailable ({Failure}); game actions remain authoritative.", ex.GetType().Name);

    private sealed record PreparedStep(List<BotOption> Options, List<BotEvent> Events, Action AfterAction);

    public IReadOnlyList<BotEvent> Step(
        GameSession session, IGameService game, IPlayerService players, ITurnService turns,
        ILogger<RandomBotAgent>? logger = null) =>
        Apply(session, game, players, turns, null, null, logger).Events;

    private PreparedStep? Prepare(GameSession session, IGameService game, IPlayerService players,
        ITurnService turns, ILogger<RandomBotAgent>? logger = null)
    {
        var events = new List<BotEvent>();
        var state = session.GetGameState();
        var player = state.GetPlayer(PlayerId);
        if (session.IsRemoved || player == null || state.Status is not (GameStatus.Setup or GameStatus.Playing))
            return null;

        void LogAction(string action, object details) => logger?.LogInformation(
            "[BOT][{BotName}][{BotId}] Room={RoomCode} Turn={TurnNumber} Phase={Phase} Selected={BotAction} Details={Details}",
            player.Name, PlayerId, session.Code, state.TurnNumber, state.Phase, action,
            JsonSerializer.Serialize(details, LogJsonOptions));

        void Emit(string name, object payload) => events.Add(new(name, payload));

        void EndPhase()
        {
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

        var options = new List<BotOption>();
        var checkVictory = false;
        void Add(string name, object details, Action apply) =>
            options.Add(new(name, details, () => { LogAction(name, details); apply(); }));
        PreparedStep Done() => new(options, events, () =>
        {
            if (checkVictory && state.CurrentPlayerId == PlayerId && players.CheckWinCondition(session, PlayerId))
                Emit("WinnerChecked", new { Id = PlayerId });
        });

        var discard = state.PendingDecisions.OfType<DiscardResourcesDecision>()
            .FirstOrDefault(d => d.PlayerId == PlayerId);
        if (discard != null)
        {
            Add("DiscardResources", new { discard.RequiredCount }, () =>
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

                if (!game.SubmitDiscardResources(session, PlayerId, selected))
                    throw new InvalidOperationException("Bot discard rejected.");

                Emit("DiscardResourcesSubmitted", new { PlayerId });
            });
            return Done();
        }

        var trade = state.PendingDecisions.OfType<TradeDecision>()
            .FirstOrDefault(d => d.TargetPlayerId == PlayerId);
        if (trade != null)
        {
            var source = state.GetPlayer(trade.SourcePlayerId);

            var valid = TradeDecision.HasValidResources(trade.OfferedResources, trade.RequestedResources);

            var validAccept = valid && source != null &&
                player.Resources.CanAfford(trade.RequestedResources) && source.Resources.CanAfford(trade.OfferedResources);

            foreach (var accept in validAccept ? new[] { false, true } : new[] { false })
                Add("RespondToTrade", new { Accept = accept, trade.OfferedResources, trade.RequestedResources }, () =>
                {
                    if (!game.SubmitTradeDecision(session, trade.TradeId, accept))
                        throw new InvalidOperationException("Bot trade response rejected.");

                    Emit("TradeDecisionSubmitted", new {
                        SourcePlayerId = trade.SourcePlayerId,
                        TargetPlayerId = PlayerId,
                        trade.TradeId,
                        IsAccepted = accept });
                });
            return Done();
        }

        if (state.Status == GameStatus.Setup && state.Phase == TurnPhase.SetupRoll)
        {
            if (!state.PlayersToRollSetupDice.Contains(PlayerId))
                return null;

            Add("RollSetupDice", new { }, () =>
            {
                var result = game.RollSetupDice(session, PlayerId);
                Emit("SetupDiceRolled", result);
            });
            return Done();
        }

        if (state.CurrentPlayerId != PlayerId)
            return null;
        if (state.Status == GameStatus.Setup && state.Phase == TurnPhase.SetupPlacement)
        {
            foreach (var node in state.Board.Nodes.Values.Where(n => n.IsStartSpace && !state.Board.IsOccupied(n.Coords)))
                Add("InitialPlacement", new {
                    NodeCoords = node.Coords,
                    AdjacentHexes = node.Coords.NodeGetHexNeighbors().Where(state.Board.Hexes.ContainsKey)
                        .Select(c => new { state.Board.Hexes[c].Terrain, state.Board.Hexes[c].NumberToken }).ToArray()
                }, () =>
                {
                    if (!game.SubmitInitialPlacement(session, PlayerId, node.Coords))
                        throw new InvalidOperationException("Bot initial placement rejected.");
                    Emit("InitialPlacementSubmitted", new { PlayerId, NodeCoords = node.Coords,
                        NextPlayerId = state.CurrentPlayerId, state.Status, state.Phase });
                });
            return Done();
        }

        checkVictory = true;
        if (state.PendingDecisions.FirstOrDefault() is ExplorationDecision decision && decision.PlayerId == PlayerId)
        {
            void Exploration(string action, object args, Func<(bool Success, List<AxialCoords>? Route)> apply) =>
                Add(action, args, () =>
                {
                    var result = apply();
                    if (!result.Success)
                        throw new InvalidOperationException("Bot exploration decision rejected.");
                    MoveEvents(result.Route);
                });
            switch (decision)
            {
                case ChooseEnemyDecision enemy:
                    foreach (var type in Enum.GetValues<EnemyType>().Where(t => EnemyDestinations(state.Board, t).Any()))
                        Exploration("ChooseEnemy", new { EnemyType = type },
                            () => (game.SubmitChooseEnemy(session, PlayerId, enemy.Id, type), null));
                    break;
                case ChooseEnemyDestinationDecision destination:
                    foreach (var hex in EnemyDestinations(state.Board, destination.EnemyType))
                        Exploration("ChooseEnemyDestination", new { HexCoords = hex, destination.EnemyType },
                            () => game.SubmitChooseEnemyDestination(session, PlayerId, destination.Id, hex));
                    break;
                case ChooseStealTargetDecision steal:
                    foreach (var target in steal.EligiblePlayerIds.Select(id => (Guid?)id).Append(null))
                        Exploration("ChooseStealTarget", new { TargetPlayerId = target },
                            () => game.SubmitChooseStealTarget(session, PlayerId, steal.Id, target));
                    break;
                case ChooseDesertificationHexDecision desert:
                    foreach (var hex in state.Board.Hexes.Values.Where(h => h.Region == Region.Africa &&
                        h.Terrain == desert.Terrain && !h.IsDesertified).Select(h => h.Coords))
                        Exploration("ChooseDesertificationHex", new { HexCoords = hex, desert.Terrain },
                            () => game.SubmitChooseDesertificationHex(session, PlayerId, desert.Id, hex));
                    break;
            }
        }
        else if (state.PendingDecisions.Count > 0 || state.PendingExplorerMove != null)
            return null;
        else if (state.Phase == TurnPhase.Roll)
        {
            if (_rolledTurn == state.TurnNumber)
                Add("EndPhase", new { state.Phase }, EndPhase);
            else
                Add("RollDice", new { }, () =>
                {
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
                });
        }
        else
        {
            Add("EndPhase", new { state.Phase }, EndPhase);
            if (state.Phase == TurnPhase.Actions)
            {
                var board = state.Board;
                if (players.CanBuildCamp(player))
                    foreach (var node in board.Nodes.Values.Where(n => n.HasTribeCounter && n.Tribe != null &&
                        board.ExplorerPositions.GetValueOrDefault(n.Coords) == PlayerId))
                        Add("ConvertExplorerToCamp", new { NodeCoords = node.Coords }, () => {

                            game.ConvertExplorerToCamp(session, PlayerId, node.Coords);

                            Emit("ExplorerConvertedToCamp", new {
                                Id = PlayerId,
                                NodeCoords = node.Coords });
                        });

                if (players.CanCreateExplorer(player) &&
                    board.ExplorerPositions.Values.Count(id => id == PlayerId) < GameConstants.MaxExplorers)
                    foreach (var node in board.Nodes.Values.Where(n => !board.IsOccupied(n.Coords) &&
                        n.Coords.NodeGetNodeNeighbors().Any(c => board.CampPositions.GetValueOrDefault(c) == PlayerId)))
                        Add("CreateExplorer", new { NodeCoords = node.Coords }, () => {

                            game.CreateExplorer(session, PlayerId, node.Coords);

                            Emit("ExplorerCreated", new { Id = PlayerId, NodeCoords = node.Coords });
                        });

                foreach (var progress in Enum.GetValues<ProgressType>())
                {
                    var level = player.Progress.GetLevel(progress);
                    if (level < GameConstants.MaxProgressLevel &&
                        player.Resources.CanAfford(GameCosts.AdvanceLevelCost(level + 1)))
                        Add("AdvanceProgress", new { ProgressType = progress, TargetLevel = level + 1 }, () => {

                            var result = players.AdvanceProgress(session, PlayerId, progress);
                            if (!result.IsSuccess)
                                throw new InvalidOperationException(result.ErrorMessage);

                            Emit("ProgressAdvanced", new { Id = PlayerId, ProgressType = progress }); });
                }

                foreach (var route in GetRoutes(state, player, players))
                    Add("MoveExplorer", new { Route = route, Cost = players.CalculateMoveCost(player, route.Count - 1) }, () => {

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
                        Add("TradeWithBank", new { Given = give, Received = receive }, () => {

                            players.TradeWithBank(session, PlayerId, give, receive);

                            Emit("BankTradeCompleted", new {
                                PlayerId,
                                Given = give,
                                Received = new Dictionary<ResourceType, int> { [receive] = 1 } }); });
                }
            }

        }

        return Done();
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
