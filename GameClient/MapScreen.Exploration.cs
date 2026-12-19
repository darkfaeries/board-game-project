using Microsoft.Xna.Framework;

namespace GameClient;

public partial class MapScreen
{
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

            DrawExplorer(position, PlayerColorToXna(player.Color), player.Id == _snapshot!.CurrentPlayerId);
        }
    }

    public event Action<ExplorationChoice, object?>? ExplorationRequested;

    private ExplorationChoice? MyChoice =>
        _snapshot?.Exploration?.Choice is { } choice && choice.PlayerId == _snapshot.YouPlayerId ? choice : null;

    private void DrawExplorationCounters()
    {
        if (_snapshot?.Status is not (GameStatus.Setup or GameStatus.Playing) ||
            _snapshot.Exploration is not { } state) return;

        foreach (var edge in state.Counters)
        {
            var position = (HexLayout.ToWorld(edge.From) + HexLayout.ToWorld(edge.To)) / 2;
            DrawDisc(position, .33f, PieceOutline);
            DrawDisc(position, .25f, TradeGold);
            DrawDiamond(position, .11f, PieceOutline);
        }

        if (state.Tiger != null) DrawEnemy(state.Tiger, true);
        if (state.Neanderthal != null) DrawEnemy(state.Neanderthal, false);
        if (state.Choice is not { } choice) return;

        var player = _snapshot.Players.FirstOrDefault(p => p.Id == choice.PlayerId);
        if (player != null && !_explorerAnimations.Any(a => a.PlayerId == player.Id))
            DrawExplorer(HexLayout.ToWorld(choice.Position), PlayerColorToXna(player.Color), true);

        if (MyChoice == null) return;
        foreach (var hex in _board.Hexes.Values.Where(h => CanTarget(choice, h)))
        {
            var corners = HexLayout.HexCorners(hex.Coords);
            for (int i = 0; i < 6; i++)
                DrawLine(corners[i], corners[(i + 1) % 6], .075f, Color.Aqua);
        }
    }

    private void DrawEnemy(AxialCoords coords, bool tiger)
    {
        var center = HexLayout.ToWorld(coords) + new Vector2(.51f, 0);
        var skin = tiger ? Color.DarkOrange : Color.BurlyWood;
        DrawDisc(center, .67f, PieceOutline);
        DrawDisc(center, .60f, tiger ? TradeGold : Color.CadetBlue);
        DrawDisc(center, .51f, tiger ? skin : Color.SaddleBrown);
        if (!tiger) DrawDisc(center, .37f, skin);
        foreach (int side in new[] { -1, 1 })
        {
            Vector2 At(float x, float y) => center + new Vector2(side * x, y);
            if (tiger)
            {
                DrawDisc(At(.19f, -.19f), .17f, PieceOutline);
                DrawDisc(At(.19f, -.19f), .10f, skin);
                DrawLine(At(.08f, -.23f), At(.04f, -.11f), .045f, PieceOutline);
                DrawDisc(At(.065f, .09f), .15f, Color.Ivory);
                DrawLine(At(.09f, .12f), At(.09f, .24f), .045f, Color.Ivory);
            }
            else
            {
                DrawLine(At(.16f, -.09f), At(0, -.05f), .07f, PieceOutline);
                DrawDisc(At(.065f, .15f), .17f, Color.SaddleBrown);
            }
            DrawDisc(At(.10f, -.015f), .065f, PieceOutline);
        }
        DrawDisc(center + new Vector2(0, .05f), .09f, tiger ? PieceOutline : Color.Peru);
    }

    private bool CanTarget(ExplorationChoice choice, Hex hex)
    {
        var state = _snapshot!.Exploration!;
        return choice.Kind switch
        {
            nameof(ChooseDesertificationHexDecision) => hex.Region == Region.Africa &&
                hex.Terrain == choice.Terrain && !state.Deserts.Contains(hex.Coords),
            nameof(ChooseEnemyDestinationDecision) => choice.Enemy == EnemyType.Neanderthal
                ? (hex.Region is Region.Africa or Region.Eurasia) && !hex.Coords.Equals(state.Neanderthal)
                : (hex.Region is Region.America or Region.Australia) && !hex.Coords.Equals(state.Tiger),
            _ => false
        };
    }

    private IEnumerable<(Rectangle Bounds, string Label, object? Value)> Options(ExplorationChoice choice)
    {
        if (choice.Kind == nameof(ChooseEnemyDecision))
        {
            yield return (new(390, 975, 340, 75), "Саблезубый тигр", EnemyType.SabertoothTiger);
            yield return (new(750, 975, 340, 75), "Неандерталец", EnemyType.Neanderthal);
        }
        if (choice.Kind == nameof(ChooseStealTargetDecision))
        {
            int x = 740 - (choice.Targets.Length + 1) * 150;
            foreach (var id in choice.Targets)
            {
                var player = _snapshot!.Players.First(p => p.Id == id);
                yield return (new(x, 975, 290, 75), player.DisplayName, id);
                x += 300;
            }
            yield return (new(x, 975, 290, 75), "Пропустить", null);
        }
    }

    private void HandleExplorationClick(ExplorationChoice choice, Point point)
    {
        foreach (var option in Options(choice))
            if (option.Bounds.Contains(point))
            {
                ExplorationRequested?.Invoke(choice, option.Value);
                return;
            }

        if (!MapArea.Contains(point) || _dragPoint != null) return;
        var world = Vector2.Transform(point.ToVector2(), Matrix.Invert(BoardToHud));
        var target = _board.Hexes.Values.MinBy(h => Vector2.DistanceSquared(world, HexLayout.ToWorld(h.Coords)));
        if (target == null || !CanTarget(choice, target)) return;
        var offset = world - HexLayout.ToWorld(target.Coords);
        var delta = new Vector2(MathF.Abs(offset.X), MathF.Abs(offset.Y));
        if (delta.Y <= HexLayout.Sqrt3 / 2 && delta.X + delta.Y / HexLayout.Sqrt3 <= 1)
            ExplorationRequested?.Invoke(choice, target.Coords);
    }

    private void DrawExplorationChoice(ExplorationChoice choice)
    {
        var title = choice.Kind switch
        {
            nameof(ChooseEnemyDecision) => "Кого переместить?",
            nameof(ChooseStealTargetDecision) => "У кого забрать случайный ресурс?",
            nameof(ChooseDesertificationHexDecision) => "Выберите подсвеченный гекс Африки для опустынивания",
            _ => choice.Enemy == EnemyType.Neanderthal
                ? "Куда переместить неандертальца? Выберите подсвеченный гекс"
                : "Куда переместить тигра? Выберите подсвеченный гекс"
        };
        _spriteBatch.Draw(_pixel, new Rectangle(100, 918, 1280, 155), PieceOutline);
        CenteredLabel(title, new Rectangle(120, 923, 1240, 50), 27);
        foreach (var option in Options(choice))
            DrawButton(option.Bounds, option.Label, !Busy, option.Bounds.Contains(HudMouse));
    }
}
