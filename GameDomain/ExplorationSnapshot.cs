public sealed record ExplorationSnapshot(
    AxialCoords? Tiger, AxialCoords? Neanderthal, BoardLayout.Edge[] Counters,
    AxialCoords[] Deserts, ExplorationChoice? Choice)
{
    public static ExplorationSnapshot FromState(GameState state)
    {
        var board = state.Board;
        var decision = state.PendingDecisions.OfType<ExplorationDecision>().FirstOrDefault();
        return new(board.SabertoothTigerPosition, board.NeanderthalPosition,
            board.ExplorationPaths.Where(p => p.Value.ExplorationCounter != null)
                .Select(p => new BoardLayout.Edge(p.Key.from, p.Key.to)).ToArray(),
            board.Hexes.Values.Where(h => h.IsDesertified).Select(h => h.Coords).ToArray(),
            decision == null ? null : new ExplorationChoice(decision.Id, decision.PlayerId,
                state.PendingExplorerMove!.Position, decision.GetType().Name,
                (decision as ChooseEnemyDestinationDecision)?.EnemyType,
                (decision as ChooseDesertificationHexDecision)?.Terrain,
                (decision as ChooseStealTargetDecision)?.EligiblePlayerIds.ToArray() ?? []));
    }
}

public sealed record ExplorationChoice(Guid Id, Guid PlayerId, AxialCoords Position, string Kind,
    EnemyType? Enemy, TerrainType? Terrain, Guid[] Targets);
