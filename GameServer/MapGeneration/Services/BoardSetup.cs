namespace GameServer;

internal sealed class BoardSetup(Random random)
{
    private static readonly int[] Rolls = [2, 3, 4, 5, 6, 8, 9, 10, 11, 12];

    public BoardState Create(Dictionary<AxialCoords, TerrainType> terrain,
        IReadOnlyList<IReadOnlyList<AxialCoords>> continents, HashSet<Path> land, HashSet<Path> sea, bool earth)
    {
        var hexes = new Dictionary<AxialCoords, Hex>();
        var regions = new[] { Region.Eurasia, Region.Africa, Region.America, Region.Australia };
      
        var groups = continents.ToList();
        while (!earth && groups.Count is > 0 and < 4)
        {
            var largest = groups.MaxBy(c => c.Count)!;
            if (largest.Count < 20) break;
            groups.Remove(largest);
            var sorted = largest.OrderBy(c => 2 * c.q + c.r).ToArray();
            groups.Add(sorted[..(sorted.Length / 2)]);
            groups.Add(sorted[(sorted.Length / 2)..]);
        }
        int index = 0;
        foreach (var continent in groups.OrderByDescending(c => c.Count))
        {
            var region = groups.Count == 1 ? Region.Africa : regions[index++ % regions.Length];
            var rolls = Rolls.ToArray();
            for (int i = 0; i < continent.Count; i++)
            {
                if (i % rolls.Length == 0) random.Shuffle(rolls);
                var c = continent[i];
                hexes.Add(c, new Hex(c, terrain[c], rolls[i % rolls.Length], earth ? EarthRegion(c) : region));
            }
        }

        var paths = land.Concat(sea).ToArray();
        var nodes = paths.SelectMany(p => new[] { p.from, p.to }).Distinct()
            .ToDictionary(c => c, c => new Node(c, null, false, false, false));
        var blocked = new HashSet<Path>();
        foreach (var c in nodes.Keys)
        foreach (var neighbor in c.NodeGetNodeNeighbors())
        {
            if (!nodes.ContainsKey(neighbor)) continue;
            var edge = new Path(c, neighbor);
            if (!land.Contains(edge) && !sea.Contains(edge)) blocked.Add(edge);
        }

        var corners = hexes.Keys.SelectMany(c => c.HexGetNeighbors()).Distinct().ToArray();
        random.Shuffle(corners);
        var adjacent = corners.ToDictionary(c => c, c => c.NodeGetHexNeighbors()
            .Where(hexes.ContainsKey).Select(h => hexes[h]).ToArray());
        var starts = corners.Where(c => adjacent[c].Any(h => h.Region == Region.Africa))
            .OrderByDescending(c => adjacent[c].Count(h => h.Region == Region.Africa))
            .ThenByDescending(c => adjacent[c].Select(h => h.Terrain).Distinct().Count()).Take(18).ToArray();
        foreach (var c in starts)
            nodes[c] = new Node(c, null, true, false, false);

        var distances = Distances(starts, nodes, blocked);
        foreach (var tribe in Enum.GetValues<Tribe>())
        {
            var region = tribe switch
            {
                Tribe.Americans => Region.America,
                Tribe.Austronesians => Region.Australia,
                _ => Region.Eurasia
            };
            var candidates = corners.Where(c => !nodes[c].IsStartSpace && !nodes[c].CanSettle &&
                    adjacent[c].All(h => h.Region != Region.Africa))
                .OrderByDescending(c => adjacent[c].Any(h => h.Region == region))
                .ThenByDescending(c => adjacent[c].Length).Take(8).ToArray();
            for (int i = 0; i < candidates.Length; i++)
            {
                var c = candidates[i];
                nodes[c] = new Node(c, tribe, false, true, i < 5);
            }
        }

        var exploration = CreateExploration(paths, distances);
        return new BoardState(hexes, nodes, exploration, blocked, land, sea)
        {
            NeanderthalPosition = hexes.Values.FirstOrDefault(h => h.Region == Region.Eurasia)?.Coords,
            SabertoothTigerPosition = hexes.Values.FirstOrDefault(h => h.Region == Region.America)?.Coords
        };
    }

    // Approximate boundaries for the 56 x 20 Earth raster cropped at 60 degrees south.
    private static Region EarthRegion(AxialCoords c)
    {
        int column = (2 * c.q + c.r) / 3;
        if (column < 23) return Region.America;
        if (column >= 44 && c.r >= 22) return Region.Australia;
        if (column <= 35 && c.r >= 14 && (column <= 32 || c.r >= 18)) return Region.Africa;
        return Region.Eurasia;
    }

    private static Dictionary<AxialCoords, int> Distances(AxialCoords[] starts,
        Dictionary<AxialCoords, Node> nodes, HashSet<Path> blocked)
    {
        var queue = new Queue<AxialCoords>(starts);
        var distance = starts.ToDictionary(c => c, _ => 0);
        while (queue.TryDequeue(out var c))
            foreach (var next in c.NodeGetNodeNeighbors())
                if (nodes.ContainsKey(next) && !blocked.Contains(new Path(c, next)) &&
                    distance.TryAdd(next, distance[c] + 1))
                    queue.Enqueue(next);
        return distance;
    }

    private Dictionary<Path, ExplorationPath> CreateExploration(Path[] paths, Dictionary<AxialCoords, int> distance)
    {
        // Classic paths.csv, ordered by combined progress so nearby crossings are cheaper.
        (int clothing, int shelter)[] requirements =
        [
            (1,0), (1,1), (2,1), (1,2), (2,2), (3,1), (1,3), (3,2), (2,3),
            (2,3), (3,2), (3,2), (2,4), (4,2), (3,4), (4,3), (4,4), (4,4)
        ];
        random.Shuffle(paths);
        var selected = paths.Where(p => distance.GetValueOrDefault(p.from) > 2 && distance.GetValueOrDefault(p.to) > 2)
            .Take(requirements.Length).OrderBy(p => Math.Min(distance[p.from], distance[p.to])).ToArray();
        var result = new Dictionary<Path, ExplorationPath>();
        var deck = Enumerable.Range(0, requirements.Length).ToArray();
        random.Shuffle(deck);
        Span<byte> id = stackalloc byte[16];
        for (int i = 0; i < selected.Length; i++)
        {
            var (clothing, shelter) = requirements[i];
            int card = deck[i];
            ExplorationCounter counter = card switch
            {
                < 4 => new AdaptationCounter { Color = (AdaptationColor)card },
                < 12 => new DesertificationCounter { Terrain = (TerrainType)(card % 4) },
                _ => new EnemyExplorationCounter { EnemyType = (EnemyType)(card % 2) }
            };
            random.NextBytes(id);
            counter.Id = new Guid(id);
            result.Add(selected[i], new ExplorationPath(clothing, shelter, (Tribe)(i % 4))
            {
                ExplorationCounter = counter
            });
        }
        return result;
    }
}
