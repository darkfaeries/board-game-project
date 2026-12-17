namespace GameServer;

/// <summary>Copies only the information the bot is allowed to see. Never serialize a domain object.</summary>
internal static class BotPlayerView
{
    internal static object Create(GameState state, Guid playerId)
    {
        var me = state.GetPlayer(playerId) ?? throw new InvalidOperationException("Bot player missing.");
        var board = state.Board;
        return new
        {
            state.Status,
            state.Phase,
            state.TurnNumber,
            You = playerId,
            state.CurrentPlayerId,
            Resources = me.Resources.Resources.ToDictionary(),
            Progress = me.Progress.Progress.ToDictionary(),
            Players = state.Players.Select(p => new { p.Id, p.Color }).ToArray(),
            Hexes = board.Hexes.Values.Select(h => new
            {
                h.Coords, h.Terrain, h.NumberToken, h.Region, h.IsDesertified
            }).ToArray(),
            Camps = board.CampPositions.Select(p => new { Node = p.Key, Player = p.Value }).ToArray(),
            Explorers = board.ExplorerPositions.Select(p => new { Node = p.Key, Player = p.Value }).ToArray(),
            board.NeanderthalPosition,
            board.SabertoothTigerPosition
        };
    }
}
