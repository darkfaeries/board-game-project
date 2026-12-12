using System.Text.Json;
using GameServer;
using Microsoft.Extensions.Logging.Abstractions;

var heights = new PngReader(NullLogger<PngReader>.Instance,
    System.IO.Path.Combine(AppContext.BaseDirectory, "MapGeneration/Templates/Earth/earth-height.png")).Read();
var factory = new BoardFactory(NullLogger<BoardFactory>.Instance,
    new CsvBoardGenerator(NullLogger<CsvBoardGenerator>.Instance),
    new ArrayHeightSource(NullLogger<ArrayHeightSource>.Instance, heights), NullLoggerFactory.Instance);

CheckLayout(factory.GetClassicBoard());
Check(factory.GetEarthBoard(), "Earth");
foreach (int seed in new[] { 0, 1, -7, 42, 12345, int.MaxValue })
{
    var board = factory.GetBySeed(seed);
    Check(board, $"seed {seed}");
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

static void Check(BoardState board, string name)
{
    CheckLayout(board);
    Console.WriteLine($"{name}: {board.Hexes.Count} hexes, {board.Nodes.Count} nodes");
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
