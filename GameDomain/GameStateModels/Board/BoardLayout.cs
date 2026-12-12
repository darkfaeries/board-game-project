// Public geometry only. Exploration rewards stay on the server.
public sealed record BoardLayout(BoardLayout.Tile[] Hexes, BoardLayout.Intersection[] Nodes, BoardLayout.Crossing[] Explorations, BoardLayout.Edge[] Blocked)
{
    public sealed record Tile(AxialCoords Coords, TerrainType Terrain, int Number, Region Region);
    public sealed record Intersection(AxialCoords Coords, Tribe? Tribe, bool Start, bool Settle, bool Settle3);
    public sealed record Crossing(AxialCoords From, AxialCoords To, int Clothing, int Shelter);
    public sealed record Edge(AxialCoords From, AxialCoords To);

    public static BoardLayout FromBoard(BoardState board) => new(
        board.Hexes.Values.Select(h => new Tile(h.Coords, h.Terrain, h.NumberToken, h.Region)).ToArray(),
        board.Nodes.Values.Select(n => new Intersection(n.Coords, n.Tribe, n.IsStartSpace,
            n.CanSettle, n.CanSettle3p)).ToArray(),
        board.ExplorationPaths.Select(p => new Crossing(p.Key.from, p.Key.to,
            p.Value.ClothingRequirement, p.Value.ShelterRequirement)).ToArray(),
        board.BlockedPaths.Select(p => new Edge(p.from, p.to)).ToArray());

    public BoardState ToDisplayBoard() => new(
        Hexes.ToDictionary(h => h.Coords, h => new Hex(h.Coords, h.Terrain, h.Number, h.Region)),
        Nodes.ToDictionary(n => n.Coords, n => new Node(n.Coords, n.Tribe, n.Start, n.Settle, n.Settle3)),
        Explorations.ToDictionary(e => new Path(e.From, e.To),
            e => new ExplorationPath(e.Clothing, e.Shelter, default)),
        Blocked.Select(e => new Path(e.From, e.To)).ToHashSet());
}
