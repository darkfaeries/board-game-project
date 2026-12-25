using System.Text.Json;
using GameServer;
using Microsoft.Extensions.Logging.Abstractions;

var heights = new PngReader(NullLogger<PngReader>.Instance,
    System.IO.Path.Combine(AppContext.BaseDirectory, "MapGeneration/Templates/Earth/earth-height.png")).Read();
var factory = new BoardFactory(NullLogger<BoardFactory>.Instance,
    new CsvBoardGenerator(NullLogger<CsvBoardGenerator>.Instance),
    new ArrayHeightSource(NullLogger<ArrayHeightSource>.Instance, heights), NullLoggerFactory.Instance);

CheckLayout(factory.GetClassicBoard());
CheckExploration(factory.GetBySeed(42));
CheckGifts(factory.GetClassicBoard());
CheckSetupOrder(factory.GetClassicBoard());

static void CheckSetupOrder(BoardState board)
{
    var state = new GameState(board);
    var session = new GameSession(NullLogger<GameSession>.Instance, state);
    var game = new GameService(NullLogger<GameService>.Instance,
        new PlayerService(NullLogger<PlayerService>.Instance),
        new BoardService("", NullLogger<BoardService>.Instance));
    foreach (var color in Enum.GetValues<PlayerColor>().Take(GameConstants.MinPlayers))
        state.Players.Add(new Player(Guid.NewGuid(), color.ToString(), color));

    Require(session.InitializeSetup(), "initialize dice setup");
    var node = board.Nodes.Values.First(node => node.IsStartSpace);
    Require(!game.SubmitInitialPlacement(session, state.Players[0].Id, node.Coords),
        "reject placement before rolling");

    // Seed two identical results to exercise rerolls independently of the remaining throw.
    var tied = state.Players.Take(2).Select(player => player.Id).ToArray();
    foreach (var id in tied)
        state.SetupRolls[id] = 12;
    var result = game.RollSetupDice(session, state.Players[2].Id);
    Require(!result.OrderFinalized && tied.All(result.PlayersToRollNext.Contains),
        "equal rolls require a reroll");

    for (int round = 0; round < 32 && !result.OrderFinalized; round++)
        foreach (var id in result.PlayersToRollNext)
            result = game.RollSetupDice(session, id);

    Require(result.OrderFinalized && state.Phase == TurnPhase.SetupPlacement &&
        state.CurrentPlayerId == result.SetupPlayerOrder[0] &&
        result.SetupPlayerOrder.ToHashSet().SetEquals(state.Players.Select(player => player.Id)),
        "finalize placement order with each player once");
    Require(game.SubmitInitialPlacement(session, result.SetupPlayerOrder[0], node.Coords),
        "first player can place a camp");
}


static void CheckGifts(BoardState board)
{
    var state = new GameState(board);
    var session = new GameSession(NullLogger<GameSession>.Instance, state);
    var players = new PlayerService(NullLogger<PlayerService>.Instance);
    var game = new GameService(NullLogger<GameService>.Instance, players,
        new BoardService("", NullLogger<BoardService>.Instance));
    var sender = new Player(Guid.NewGuid(), "Sender", PlayerColor.Red);
    var recipient = new Player(Guid.NewGuid(), "Recipient", PlayerColor.Blue);
    state.Players.AddRange([sender, recipient]);
    var bone = new Dictionary<ResourceType, int> { [ResourceType.Bone] = 1 };

    var gift = game.TradeWithPlayer(session, sender.Id, recipient.Id, bone, []);
    Require(game.SubmitTradeDecision(session, gift, true), "accept gift");
    Require(sender.Resources.Get(ResourceType.Bone) == 0 &&
        recipient.Resources.Get(ResourceType.Bone) == 2, "transfer gift once");
    Require(!game.SubmitTradeDecision(session, gift, true), "reject duplicate gift acceptance");

    var request = game.TradeWithPlayer(session, sender.Id, recipient.Id, [], bone);
    Require(game.SubmitTradeDecision(session, request, true), "accept resource request");
    Require(sender.Resources.Get(ResourceType.Bone) == 1 &&
        recipient.Resources.Get(ResourceType.Bone) == 1, "transfer requested resource");

    var declined = game.TradeWithPlayer(session, sender.Id, recipient.Id, bone, []);
    Require(game.SubmitTradeDecision(session, declined, false) &&
        sender.Resources.Get(ResourceType.Bone) == 1, "declined gift leaves resources unchanged");
    Require(!players.TradeWithPlayer(session, sender.Id, recipient.Id, [], []), "reject empty trade");
    Require(!players.TradeWithPlayer(session, sender.Id, recipient.Id,
        new() { [ResourceType.Meat] = 1 }, bone) &&
        recipient.Resources.Get(ResourceType.Bone) == 1, "failed trade leaves balances unchanged");

    Require(players.TradeWithPlayer(session, sender.Id, recipient.Id, bone,
        new() { [ResourceType.Hides] = 1 }) && sender.Resources.Get(ResourceType.Hides) == 2 &&
        recipient.Resources.Get(ResourceType.Bone) == 2, "regular trade still works");
}

static void CheckExploration(BoardState board)
{
    var state = new GameState(board);
    var session = new GameSession(NullLogger<GameSession>.Instance, state);
    var game = new GameService(NullLogger<GameService>.Instance,
        new PlayerService(NullLogger<PlayerService>.Instance), new BoardService("", NullLogger<BoardService>.Instance));
    var player = new Player(Guid.NewGuid(), "Explorer", PlayerColor.Red);
    state.Players.Add(player);
    state.CurrentPlayerId = player.Id;
    foreach (var resource in Enum.GetValues<ResourceType>()) player.Resources.Add(resource, 10);

    var middle = board.Nodes.Keys.First(n => n.NodeGetNodeNeighbors()
        .Count(m => board.Nodes.ContainsKey(m) && !board.BlockedPaths.Contains(new Path(n, m))) >= 2);
    var ends = middle.NodeGetNodeNeighbors()
        .Where(m => board.Nodes.ContainsKey(m) && !board.BlockedPaths.Contains(new Path(middle, m))).ToArray();
    var desert = board.Hexes.Values.First(h => h.Region == Region.Africa);
    board.ExplorationPaths.Clear();
    board.ExplorationPaths[new Path(ends[0], middle)] = new(0, 0, default)
        { ExplorationCounter = new EnemyExplorationCounter() };
    board.ExplorationPaths[new Path(middle, ends[1])] = new(0, 0, default)
        { ExplorationCounter = new DesertificationCounter { Terrain = desert.Terrain } };
    board.ExplorerPositions.Add(ends[0], player.Id);

    var options = new JsonSerializerOptions(JsonSerializerDefaults.Web);
    ExplorationSnapshot Read() => JsonSerializer.Deserialize<ExplorationSnapshot>(
        JsonSerializer.Serialize(ExplorationSnapshot.FromState(state), options), options);

    Require(Read().Counters.Length == 2 && Read().Neanderthal != null, "initial counters");
    game.MoveExplorer(session, player.Id, [ends[0], middle, ends[1]]);
    var paused = Read();
    Require(paused.Counters.Length == 1 && paused.Choice.Position.Equals(middle), "pause at first counter");
    Require(game.SubmitChooseEnemy(session, player.Id, paused.Choice.Id, EnemyType.SabertoothTiger), "choose tiger");
    var target = board.Hexes.Values.First(h => h.Region == Region.America && !h.Coords.Equals(paused.Tiger));
    Require(game.SubmitChooseEnemyDestination(session, player.Id, Read().Choice.Id, target.Coords).isSuccess,
        "move tiger");
    var next = Read();
    Require(next.Tiger.Equals(target.Coords) && next.Choice.Terrain == desert.Terrain, "continue to second counter");
    Require(game.SubmitChooseDesertificationHex(session, player.Id, next.Choice.Id, desert.Coords).isSuccess,
        "desertification");
    var done = Read();
    Require(done.Choice == null && done.Counters.Length == 0 && done.Deserts.Contains(desert.Coords) &&
        board.ExplorerPositions[ends[1]] == player.Id, "finish on last counter");
    game.MoveExplorer(session, player.Id, [ends[1], middle, ends[0]]);
    Require(player.ExplorationCounters.Count == 2 && Read().Choice == null, "no repeat rewards");
}
int classicHexes = factory.GetClassicBoard().Hexes.Count;
Console.WriteLine($"Classic: {classicHexes} hexes");
Check(factory.GetEarthBoard(), "Earth", classicHexes);
foreach (int seed in new[] { 0, 1, -7, 42, 12345, int.MaxValue, -61, -1645346795 })
{
    var board = factory.GetBySeed(seed);
    Check(board, $"seed {seed}", classicHexes);
    var repeat = factory.GetBySeed(seed);
    Require(board.LandPaths.SetEquals(repeat.LandPaths) && board.SeaPaths.SetEquals(repeat.SeaPaths) &&
        board.Hexes.Values.All(h => repeat.Hexes[h.Coords].NumberToken == h.NumberToken &&
            repeat.Hexes[h.Coords].Terrain == h.Terrain) &&
        board.Nodes.Values.All(n => repeat.Nodes[n.Coords].Tribe == n.Tribe &&
            repeat.Nodes[n.Coords].IsStartSpace == n.IsStartSpace) &&
        board.ExplorationPaths.All(e => repeat.ExplorationPaths[e.Key].ExplorationCounter.Id ==
            e.Value.ExplorationCounter.Id), "seed reproducibility");
}

static void Require(bool condition, string message)
{
    if (!condition) throw new InvalidOperationException(message);
}

static void Check(BoardState board, string name, int classicHexes)
{
    CheckLayout(board);
    Console.WriteLine($"{name}: {board.Hexes.Count} hexes, {board.Nodes.Count} nodes");
    Require(Math.Abs(board.Hexes.Count - classicHexes) <= 7, $"{name}: land count differs from classic");
    Require(board.Hexes.Values.All(h => h.NumberToken is >= 2 and <= 12 and not 7), "production");
    Require(board.Hexes.Values.Select(h => h.Region).Distinct().Count() == 4, "regions");
    var starts = board.Nodes.Values.Where(n => n.IsStartSpace).ToArray();
    Require(starts.Length == 18 && starts.All(n => !n.CanSettle &&
        n.Coords.NodeGetHexNeighbors().Any(c => board.Hexes.GetValueOrDefault(c)?.Region == Region.Africa)), "starts");
    foreach (var tribe in Enum.GetValues<Tribe>())
    {
        var camps = board.Nodes.Values.Where(n => n.Tribe == tribe).ToArray();
        Require(camps.Length == 8 && camps.Count(n => n.CanSettle3p) == 5 &&
            camps.All(n => n.CanSettle && n.Coords.NodeGetHexNeighbors().Any(board.Hexes.ContainsKey)), "settlements");
    }
    foreach (int count in new[] { 3, 4 })
    {
        var state = new GameState(board);
        foreach (var color in Enum.GetValues<PlayerColor>().Take(count))
            state.Players.Add(new Player(Guid.NewGuid(), color.ToString(), color));
        var session = new GameSession(NullLogger<GameSession>.Instance, state);
        Require(session.InitializeSetup(), "setup");
        new BoardService("", NullLogger<BoardService>.Instance).SetupBoard(session, count);
        Require(board.Nodes.Values.Count(n => n.HasTribeCounter) ==
            (count == 3 ? 20 : 32), "player count");
    }
    var roads = board.LandPaths.Concat(board.SeaPaths).ToHashSet();
    Require(board.ExplorationPaths.Count == 18 && board.ExplorationPaths.All(e =>
        roads.Contains(e.Key) && e.Value.ExplorationCounter != null), "exploration");
    var queue = new Queue<AxialCoords>();
    queue.Enqueue(starts[0].Coords);
    var seen = new HashSet<AxialCoords>();
    while (queue.TryDequeue(out var c))
    {
        if (!seen.Add(c)) continue;
        foreach (var next in c.NodeGetNodeNeighbors().Where(board.Nodes.ContainsKey))
        {
            var edge = new Path(c, next);
            Require(roads.Contains(edge) != board.BlockedPaths.Contains(edge), "path classification");
            if (roads.Contains(edge)) queue.Enqueue(next);
        }
    }
    Require(seen.SetEquals(board.Nodes.Keys), "connectivity");
}

static void CheckLayout(BoardState board)
{
    var options = new JsonSerializerOptions(JsonSerializerDefaults.Web);
    var json = JsonSerializer.Serialize(BoardLayout.FromBoard(board), options);
    var display = JsonSerializer.Deserialize<BoardLayout>(json, options)!.ToDisplayBoard();
    Require(display.Hexes.Count == board.Hexes.Count && board.Hexes.All(pair =>
        display.Hexes[pair.Key].Terrain == pair.Value.Terrain &&
        display.Hexes[pair.Key].NumberToken == pair.Value.NumberToken), "display hexes");
    Require(board.Nodes.All(pair => display.Nodes[pair.Key].IsStartSpace == pair.Value.IsStartSpace &&
        display.Nodes[pair.Key].Tribe == pair.Value.Tribe), "display nodes");
    Require(display.BlockedPaths.SetEquals(board.BlockedPaths) &&
        board.ExplorationPaths.All(pair => display.ExplorationPaths[pair.Key].ClothingRequirement ==
            pair.Value.ClothingRequirement && display.ExplorationPaths[pair.Key].ShelterRequirement ==
            pair.Value.ShelterRequirement), "display paths");
}
