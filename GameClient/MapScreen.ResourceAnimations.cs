using FontStashSharp;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace GameClient;

public partial class MapScreen
{
    private static class ProductionTiming
    {
        public const float Enter = .15f, Hold = .70f, Leave = .25f;
        public const float PopStart = .15f, PopDuration = .20f, FlightStart = .50f;
        public const float Flight = .65f, Stagger = .07f, MaxStagger = .28f, Pulse = .30f;
        public const float IconSize = 38, InitialScale = .7f, ArrivalScale = .8f;
        public const float Rise = 16, Arc = 95, Brightness = .12f, CountScale = 1.12f;
    }

    private sealed class ProductionTile
    {
        public required AxialCoords Coords;
        public required Vector2[] Corners;
        public required VertexPositionColor[] Fill;
        public float Age;
    }

    private sealed class ProductionIcon
    {
        public required AxialCoords Camp;
        public int ResourceIndex, Amount, Lane;
        public Vector2 PopupOffset;
        public bool Local;
        public float Age, Delay;
        public string Text = "";
    }

    private readonly List<ProductionTile> _productionTiles = new();
    private readonly List<ProductionIcon> _productionIcons = new();
    private readonly Queue<RollPhaseCompletedEvent> _productionQueue = new();
    private readonly HashSet<Guid> _seenProductions = new();
    private readonly int[] _actualResources = new int[Resources.Length];
    private readonly int[] _displayedResources = new int[Resources.Length];
    private readonly float[] _productionHudPulse = new float[Resources.Length];
    private bool _productionInitialized;
    private string? _productionGame;
    private Guid? _productionPlayer;

    private static float ProductionEase(float value)
    {
        float t = Math.Clamp(value, 0, 1);
        return t * t * (3 - 2 * t);
    }

    private void ResetResourceAnimations()
    {
        _productionTiles.Clear();
        _productionIcons.Clear();
        _productionQueue.Clear();
        _seenProductions.Clear();
        Array.Clear(_productionHudPulse);
        _productionInitialized = false;
        _productionGame = null;
        _productionPlayer = null;
    }

    public void CancelResourceAnimations() => ResetResourceAnimations();

    private void ApplyResourceProductionSnapshot(GameSnapshot snapshot)
    {
        bool baseline = !_productionInitialized || _productionGame != snapshot.GameCode ||
                        _productionPlayer != snapshot.YouPlayerId;
        if (baseline) ResetResourceAnimations();
        _productionInitialized = true;
        _productionGame = snapshot.GameCode;
        _productionPlayer = snapshot.YouPlayerId;

        // Events are paired only with REST requests begun after their receipt. Never infer
        // production from a positive inventory delta (trade/exploration can do that too).
        foreach (var roll in snapshot.Productions)
        {
            if (roll.Production is not { } production) continue;
            if (!_seenProductions.Add(production.EventId)) continue;
            if (!baseline && roll.DiceRoll != 7 && snapshot.Status == GameStatus.Playing &&
                snapshot.WinnerPlayerId is null)
                _productionQueue.Enqueue(roll);
        }

        var earned = new int[Resources.Length];
        foreach (var roll in _productionQueue)
        foreach (var grant in roll.Production!.Grants)
        {
            int index = Array.FindIndex(Resources, entry => entry.Type == grant.Resource);
            if (index >= 0 && grant.PlayerId == snapshot.YouPlayerId && grant.Amount > 0)
                earned[index] += grant.Amount;
        }
        var canAnimate = new bool[Resources.Length];
        bool finished = snapshot.Status != GameStatus.Playing || snapshot.WinnerPlayerId is not null;
        for (int i = 0; i < Resources.Length; i++)
        {
            int actual = snapshot.You?.Resource(Resources[i].Type) ?? 0;
            canAnimate[i] = !baseline && !finished && actual == _actualResources[i] + earned[i];
            if (!canAnimate[i])
            {
                for (int j = _productionIcons.Count - 1; j >= 0; j--)
                    if (_productionIcons[j].Local && _productionIcons[j].ResourceIndex == i)
                        _productionIcons.RemoveAt(j);
                _displayedResources[i] = actual;
                _productionHudPulse[i] = 0;
            }
            _actualResources[i] = actual;
        }
        if (finished)
        {
            _productionTiles.Clear();
            _productionIcons.Clear();
            _productionQueue.Clear();
        }
        while (_productionQueue.TryDequeue(out var roll))
            StartResourceProduction(roll.Production!, roll.DiceRoll, snapshot, canAnimate);
    }

    private void StartResourceProduction(ResourceProduction production, int diceRoll, GameSnapshot snapshot, bool[] canAnimate)
    {
        foreach (var position in production.Hexes)
        {
            var coords = new AxialCoords(position.Q, position.R);
            if (!_board.Hexes.TryGetValue(coords, out var hex) || hex.IsDesertified ||
                hex.NumberToken != diceRoll || !_terrainTextures.ContainsKey(hex.Terrain)) continue;
            var existing = _productionTiles.Find(tile => tile.Coords.Equals(coords));
            if (existing is not null) { existing.Age = 0; continue; }
            var corners = HexLayout.HexCorners(coords);
            var fill = new VertexPositionColor[18];
            Vector2 center = HexLayout.ToWorld(coords);
            for (int i = 0; i < 6; i++)
            {
                fill[i * 3] = new(new Vector3(center, 0), Color.White);
                fill[i * 3 + 1] = new(new Vector3(corners[i], 0), Color.White);
                fill[i * 3 + 2] = new(new Vector3(corners[(i + 1) % 6], 0), Color.White);
            }
            _productionTiles.Add(new ProductionTile { Coords = coords, Corners = corners, Fill = fill });
        }

        // Group equal rewards at a camp. Different resource types get stable, separate lanes.
        foreach (var group in production.Grants.Where(grant => grant.Amount > 0)
                     .GroupBy(grant => (grant.PlayerId, grant.Camp, grant.Resource)))
        {
            int index = Array.FindIndex(Resources, entry => entry.Type == group.Key.Resource);
            if (index < 0) continue;
            bool local = group.Key.PlayerId == snapshot.YouPlayerId;
            if (local && !canAnimate[index]) continue;
            var coords = new AxialCoords(group.Key.Camp.Q, group.Key.Camp.R);
            var player = snapshot.Players.FirstOrDefault(player => player.Id == group.Key.PlayerId);
            if (player is null || !player.Camps.Any(camp => camp.Q == coords.q && camp.R == coords.r)) continue;
            int lane = _productionIcons.Count(icon => icon.Camp.Equals(coords));
            int amount = group.Sum(grant => grant.Amount);
            _productionIcons.Add(new ProductionIcon
            {
                Camp = coords, ResourceIndex = index, Amount = amount, Local = local, Lane = lane,
                PopupOffset = FindProductionPopupOffset(coords, lane),
                Delay = Math.Min(ProductionTiming.MaxStagger, _productionIcons.Count * ProductionTiming.Stagger),
                Text = $"+{amount}"
            });
        }
    }

    private Vector2 FindProductionPopupOffset(AxialCoords camp, int lane)
    {
        Matrix transform = BoardToHud;
        Vector2 campPosition = Vector2.Transform(HexLayout.ToWorld(camp), transform);
        Vector2 preferred = new((lane % 3 - 1) * 55, -58 - lane / 3 * 44);
        Vector2 best = preferred;
        float bestScore = float.MaxValue;
        for (int candidate = 0; candidate < 15; candidate++)
        {
            int column = candidate % 5;
            float x = column == 0 ? 0 : (column % 2 == 0 ? 1 : -1) * ((column + 1) / 2) * 24;
            Vector2 offset = preferred + new Vector2(x, -(candidate / 5) * 14);
            if (lane < 3 && (offset - new Vector2(0, ProductionTiming.Rise)).LengthSquared() > 110 * 110)
                continue;
            Vector2 center = campPosition + offset - new Vector2(0, ProductionTiming.Rise);
            float score = offset.Length() * 2;
            foreach (var hex in _board.Hexes.Values)
            {
                if (hex.NumberToken <= 0) continue;
                float clearance = NumberTokenDiameter * transform.M11 / 2 + 28;
                float overlap = Math.Max(0, clearance - Vector2.Distance(center,
                    Vector2.Transform(HexLayout.ToWorld(hex.Coords), transform)));
                score += overlap * overlap;
            }
            foreach (var other in _productionIcons)
            {
                Vector2 otherCenter = Vector2.Transform(HexLayout.ToWorld(other.Camp), transform) +
                    other.PopupOffset - new Vector2(0, ProductionTiming.Rise);
                float overlap = Math.Max(0, 60 - Vector2.Distance(center, otherCenter));
                score += overlap * overlap;
            }
            if (!MapArea.Contains(center)) score += 10000;
            if (score < bestScore) { bestScore = score; best = offset; }
        }
        return best;
    }

    private void UpdateResourceAnimations(float seconds)
    {
        seconds = Math.Max(0, seconds);
        for (int i = 0; i < _productionHudPulse.Length; i++)
            _productionHudPulse[i] = Math.Max(0, _productionHudPulse[i] - seconds);
        for (int i = _productionTiles.Count - 1; i >= 0; i--)
        {
            _productionTiles[i].Age += seconds;
            if (_productionTiles[i].Age >= ProductionTiming.Enter + ProductionTiming.Hold + ProductionTiming.Leave)
                _productionTiles.RemoveAt(i);
        }
        for (int i = _productionIcons.Count - 1; i >= 0; i--)
        {
            var icon = _productionIcons[i];
            icon.Age += seconds;
            if (icon.Age < ProductionTiming.FlightStart + icon.Delay + ProductionTiming.Flight) continue;
            if (icon.Local)
            {
                _displayedResources[icon.ResourceIndex] = Math.Min(_actualResources[icon.ResourceIndex],
                    _displayedResources[icon.ResourceIndex] + icon.Amount);
                _productionHudPulse[icon.ResourceIndex] = ProductionTiming.Pulse;
            }
            _productionIcons.RemoveAt(i);
        }
        for (int i = 0; i < Resources.Length; i++)
        {
            bool pending = false;
            foreach (var icon in _productionIcons)
                if (icon.Local && icon.ResourceIndex == i) { pending = true; break; }
            if (!pending) _displayedResources[i] = _actualResources[i];
        }
    }

    private static float ProductionTileAlpha(ProductionTile tile) =>
        ProductionEase(tile.Age / ProductionTiming.Enter) *
        (1 - ProductionEase((tile.Age - ProductionTiming.Enter - ProductionTiming.Hold) / ProductionTiming.Leave));

    private float ProductionTokenAlpha(AxialCoords coords)
    {
        foreach (var tile in _productionTiles)
            if (tile.Coords.Equals(coords)) return ProductionTileAlpha(tile);
        return 0;
    }

    // Reuses hover colors, glow texture and line primitives, but not hover state or geometry.
    private void DrawProductionTiles(Matrix world)
    {
        if (_productionTiles.Count == 0) return;
        _effect.World = world;
        foreach (var tile in _productionTiles)
        {
            _effect.Alpha = ProductionTileAlpha(tile) * ProductionTiming.Brightness;
            foreach (var pass in _effect.CurrentTechnique.Passes)
            {
                pass.Apply();
                _graphicsDevice.DrawUserPrimitives(PrimitiveType.TriangleList, tile.Fill, 0, 6);
            }
        }
        _effect.Alpha = 1;
        _spriteBatch.Begin(rasterizerState: _mapClip, samplerState: SamplerState.LinearClamp);
        foreach (var tile in _productionTiles)
        {
            float alpha = ProductionTileAlpha(tile);
            for (int i = 0; i < 6; i++)
            {
                Vector2 a = Vector2.Transform(tile.Corners[i], world);
                Vector2 b = Vector2.Transform(tile.Corners[(i + 1) % 6], world);
                DrawCenteredLine(a, b, 13, ResourceGlowColor * (.06f * alpha));
                DrawCenteredLine(a, b, 8, ResourceGlowColor * (.13f * alpha));
                DrawCenteredLine(a, b, 4, ResourceGlowColor * (.24f * alpha));
                DrawCenteredLine(a, b, 2, ResourceContourColor * alpha);
            }
        }
        _spriteBatch.End();
        _graphicsDevice.RasterizerState = _mapClip;
        _graphicsDevice.DepthStencilState = DepthStencilState.None;
    }

    // Called inside the HUD batch, after the dock and before all modal windows.
    private void DrawProductionIcons()
    {
        foreach (var icon in _productionIcons)
        {
            float pop = ProductionEase((icon.Age - ProductionTiming.PopStart) / ProductionTiming.PopDuration);
            if (pop <= 0) continue;
            float flight = Math.Clamp((icon.Age - ProductionTiming.FlightStart - icon.Delay) / ProductionTiming.Flight, 0, 1);
            Vector2 start = Vector2.Transform(HexLayout.ToWorld(icon.Camp), BoardToHud) +
                icon.PopupOffset - new Vector2(0, ProductionTiming.Rise * pop);
            Vector2 position = start;
            float alpha = pop, scale = MathHelper.Lerp(ProductionTiming.InitialScale, 1, pop);
            if (icon.Local)
            {
                Vector2 end = ResourceIconBounds(icon.ResourceIndex).Center.ToVector2();
                Vector2 control = (start + end) / 2 - new Vector2(0, ProductionTiming.Arc);
                float t = ProductionEase(flight), inverse = 1 - t;
                position = inverse * inverse * start + 2 * inverse * t * control + t * t * end;
                scale *= MathHelper.Lerp(1, ProductionTiming.ArrivalScale, t);
                alpha *= 1 - ProductionEase((flight - .85f) / .15f);
            }
            else alpha *= 1 - ProductionEase(flight);
            float size = ProductionTiming.IconSize * scale;
            var texture = _art[Resources[icon.ResourceIndex].Icon];
            _spriteBatch.Draw(texture, position, null, Color.White * alpha, 0,
                new Vector2(texture.Width, texture.Height) / 2,
                new Vector2(size / texture.Width, size / texture.Height), SpriteEffects.None, 0);
            float textAlpha = alpha * (1 - ProductionEase(flight / .25f));
            var font = _numberFontSystem.GetFont(28);
            var textPosition = position + new Vector2(size / 2 + 2, -15);
            _spriteBatch.DrawString(font, icon.Text, textPosition + new Vector2(1, 2), Color.Black * textAlpha);
            _spriteBatch.DrawString(font, icon.Text, textPosition, Ivory * textAlpha);
        }
    }
}
