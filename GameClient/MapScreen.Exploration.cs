using Microsoft.Xna.Framework;

namespace GameClient;

public partial class MapScreen
{
    private readonly HashSet<Path> _collectedExplorationPaths = new();
    private readonly List<ExplorerAnimation> _explorerAnimations = new();
    private const float ExplorerStepSeconds = .34f;

    private sealed class ExplorerAnimation(Guid playerId, List<AxialCoords> route)
    {
        public Guid PlayerId { get; } = playerId;
        public List<AxialCoords> Route { get; } = new(route);
        public float Elapsed { get; set; }
    }

    public void ApplyExplorerMove(ExplorerMovedEvent move)
    {
        var route = move.Route;
        if (route.Count < 2) return;

        for (int i = 1; i < route.Count; i++)
        {
            var path = new Path(route[i - 1], route[i]);
            if (_board.ExplorationPaths.ContainsKey(path))
                _collectedExplorationPaths.Add(path);
        }

        var continuing = _explorerAnimations.FindLast(animation =>
            animation.PlayerId == move.Id && animation.Route[^1].Equals(route[0]));
        if (continuing is null)
            _explorerAnimations.Add(new ExplorerAnimation(move.Id, route));
        else
            continuing.Route.AddRange(route.Skip(1));
    }

    private void UpdateExplorerAnimations(float elapsedSeconds)
    {
        foreach (var animation in _explorerAnimations)
            animation.Elapsed += elapsedSeconds;

        _explorerAnimations.RemoveAll(animation =>
            animation.Elapsed >= (animation.Route.Count - 1) * ExplorerStepSeconds);
    }

    private bool IsExplorerAnimating(Guid playerId, CoordDto explorer) =>
        _explorerAnimations.Any(animation => animation.PlayerId == playerId &&
            animation.Route.Any(coords => coords.q == explorer.Q && coords.r == explorer.R));

    private void DrawExplorerAnimations()
    {
        foreach (var animation in _explorerAnimations)
        {
            var player = _snapshot?.Players.FirstOrDefault(player => player.Id == animation.PlayerId);
            if (player is null) continue;

            var route = animation.Route;
            float stepProgress = animation.Elapsed / ExplorerStepSeconds;
            int step = Math.Min((int)stepProgress, route.Count - 2);
            var from = HexLayout.ToWorld(route[step]);
            var to = HexLayout.ToWorld(route[step + 1]);
            var position = Vector2.Lerp(from, to, MathHelper.Clamp(stepProgress - step, 0f, 1f));

            if (step > 0)
                DrawLine(HexLayout.ToWorld(route[step - 1]), from, .08f, TradeGold * .55f);
            if (Vector2.DistanceSquared(from, position) > .0001f)
                DrawLine(from, position, .12f, TradeGold);

            DrawDisc(position, .75f, TradeGold * .45f);
            DrawDiamond(position, .55f, PieceOutline);
            DrawDiamond(position, .42f, PlayerColorToXna(player.Color));
        }
    }

    private void DrawExplorationCounters()
    {
        if (_snapshot?.Status is not (GameStatus.Setup or GameStatus.Playing)) return;

        foreach (var (path, exploration) in _board.ExplorationPaths)
        {
            if (exploration.ClothingRequirement == 0 && exploration.ShelterRequirement == 0 ||
                _collectedExplorationPaths.Contains(path))
                continue;

            var position = (HexLayout.ToWorld(path.from) + HexLayout.ToWorld(path.to)) / 2;
            DrawDisc(position, .33f, PieceOutline);
            DrawDisc(position, .25f, TradeGold);
            DrawDiamond(position, .11f, PieceOutline);
        }
    }
}
