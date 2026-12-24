using FontStashSharp;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace GameClient;

public partial class MapScreen
{
    private static readonly Rectangle ResourcePanelBounds = new(28, 958, 740, 104);
    private static readonly Color ResourceContourColor = new(255, 229, 160);
    private static readonly Color ResourceGlowColor = new(255, 208, 128);
    private const float ResourceHighlightEnterSeconds = .15f;
    private const float ResourceHighlightLeaveSeconds = .20f;
    private const float ResourceTerrainDimming = .35f;
    private ResourceType? _hoveredResource;
    private TerrainType? _highlightedTerrain;
    private float _resourceHighlightAlpha;
    private readonly float[] _resourceHighlightWeights = new float[Resources.Length];
    private readonly TerrainType?[] _resourceTerrains = new TerrainType?[Resources.Length];
    private readonly Dictionary<TerrainType, (Mesh? Rim, Mesh? Glow, Mesh? Desert)> _resourceHighlightMeshes = new();
    private readonly Dictionary<Hex, bool> _resourceHighlightHexStates = new();
    private Matrix _resourceHighlightTransform;
    private BasicEffect _resourceHighlightEffect = null!;
    private Texture2D _resourceHudGlow = null!;

    // Both drawing and hit testing use these same design-space rectangles.
    private static Rectangle ResourceSlotBounds(int index) => new(104 + index * 160, 978, 144, 66);
    private static Rectangle ResourceIconBounds(int index)
    {
        var slot = ResourceSlotBounds(index);
        return new Rectangle(slot.X, slot.Y + 3, 58, 58);
    }
    private static Rectangle ResourceCountBounds(int index)
    {
        var slot = ResourceSlotBounds(index);
        return new Rectangle(slot.X + 76, slot.Y + 10, 68, 45);
    }

    private bool CanShowResourceHighlight => _snapshot?.You is not null &&
        _snapshot.Status != GameStatus.Finished && !IsGameOver &&
        !HasPendingDiscards && !HasIncomingTradeForMe && !_tradeOpen && !HasExplorationOptions;

    private void LoadResourceHighlight()
    {
        _resourceHighlightEffect = new BasicEffect(_graphicsDevice) { VertexColorEnabled = true };
        // Reuse the domain's actual production mapping, not enum casts or a second rules table.
        for (int i = 0; i < Resources.Length; i++)
            _resourceTerrains[i] = _board.Hexes.Values
                .FirstOrDefault(hex => hex.GetProducedResource() == Resources[i].Type)?.Terrain;

        const int size = 64;
        var pixels = new Color[size * size];
        for (int y = 0; y < size; y++)
        for (int x = 0; x < size; x++)
        {
            float distance = new Vector2((x + .5f) / size * 2 - 1, (y + .5f) / size * 2 - 1).Length();
            float alpha = Math.Clamp(1 - distance, 0, 1);
            pixels[y * size + x] = Color.White * (alpha * alpha);
        }
        _resourceHudGlow = new Texture2D(_graphicsDevice, size, size);
        _resourceHudGlow.SetData(pixels);
        EnsureResourceHighlightGeometry(BoardToHud * HudToScreen);
    }

    private void ResetResourceHighlight()
    {
        _hoveredResource = null;
        _highlightedTerrain = null;
        _resourceHighlightAlpha = 0;
        Array.Clear(_resourceHighlightWeights);
    }

    private void UpdateResourceHighlight(float seconds, Point? pointer)
    {
        if (pointer is not { } mouse || !DesignArea.Contains(mouse) || !CanShowResourceHighlight)
        {
            ResetResourceHighlight();
            return;
        }
        _hoveredResource = null;
        _highlightedTerrain = null;
        int hovered = -1;
        for (int i = 0; i < Resources.Length; i++)
        {
            if (!ResourceSlotBounds(i).Contains(mouse)) continue;
            hovered = i;
            _hoveredResource = Resources[i].Type;
            _highlightedTerrain = _resourceTerrains[i];
            break;
        }
        _resourceHighlightAlpha = 0;
        for (int i = 0; i < Resources.Length; i++)
        {
            float step = Math.Max(0, seconds) / (i == hovered ? ResourceHighlightEnterSeconds : ResourceHighlightLeaveSeconds);
            _resourceHighlightWeights[i] = i == hovered && _highlightedTerrain is not null
                ? Math.Min(1, _resourceHighlightWeights[i] + step)
                : Math.Max(0, _resourceHighlightWeights[i] - step);
            _resourceHighlightAlpha = Math.Max(_resourceHighlightAlpha, _resourceHighlightWeights[i]);
        }
    }

    private float ResourceTerrainStrength(TerrainType terrain)
    {
        for (int i = 0; i < _resourceTerrains.Length; i++)
            if (_resourceTerrains[i] == terrain) return _resourceHighlightWeights[i];
        return 0;
    }

    private float ResourceTerrainBrightness(TerrainType terrain) =>
        1 - ResourceTerrainDimming * (_resourceHighlightAlpha - ResourceTerrainStrength(terrain));

    private void EnsureResourceHighlightGeometry(Matrix transform)
    {
        bool changed = transform != _resourceHighlightTransform || _resourceHighlightHexStates.Count != _board.Hexes.Count;
        foreach (var hex in _board.Hexes.Values)
            changed |= !_resourceHighlightHexStates.TryGetValue(hex, out bool desert) || desert != hex.IsDesertified;
        if (!changed) return;

        DisposeResourceHighlightMeshes();
        _resourceHighlightTransform = transform;
        foreach (var terrain in _terrainTextures.Keys)
        {
            var rim = new MeshBuilder();
            var glow = new MeshBuilder();
            var desert = new MeshBuilder();
            bool hasEdges = false, hasDesert = false;
            var edges = new HashSet<(Vector2 From, Vector2 To)>();
            foreach (var hex in _board.Hexes.Values)
            {
                if (hex.Terrain != terrain) continue;
                var corners = HexLayout.HexCorners(hex.Coords);
                if (hex.IsDesertified)
                {
                    desert.AddConvexPolygon(corners.Select(p => Vector2.Transform(p, transform)).ToArray(), Color.Black);
                    hasDesert = true;
                    continue;
                }
                for (int i = 0; i < corners.Length; i++)
                {
                    Vector2 a = corners[i], b = corners[(i + 1) % corners.Length];
                    if (a.X > b.X || (a.X == b.X && a.Y > b.Y)) (a, b) = (b, a);
                    if (!edges.Add((a, b))) continue;
                    a = Vector2.Transform(a, transform);
                    b = Vector2.Transform(b, transform);
                    rim.AddLine(a, b, 2.75f, ResourceContourColor * .90f);
                    var direction = Vector2.Normalize(b - a);
                    var normal = new Vector2(-direction.Y, direction.X);
                    AddResourceGlowSide(glow, a, b, normal);
                    AddResourceGlowSide(glow, a, b, -normal);
                    hasEdges = true;
                }
            }
            // A terrain with only desertified tiles needs no outline buffers.
            if (hasEdges || hasDesert)
                _resourceHighlightMeshes[terrain] = (hasEdges ? rim.Build(_graphicsDevice) : null,
                    hasEdges ? glow.Build(_graphicsDevice) : null,
                    hasDesert ? desert.Build(_graphicsDevice) : null);
        }
        foreach (var hex in _board.Hexes.Values) _resourceHighlightHexStates[hex] = hex.IsDesertified;
    }

    private static void AddResourceGlowSide(MeshBuilder builder, Vector2 a, Vector2 b, Vector2 normal)
    {
        int first = builder.AddVertex(a, ResourceGlowColor * .30f);
        int second = builder.AddVertex(b, ResourceGlowColor * .30f);
        int third = builder.AddVertex(b + normal * 7.5f, Color.Transparent);
        int fourth = builder.AddVertex(a + normal * 7.5f, Color.Transparent);
        builder.AddTriangle(first, second, third);
        builder.AddTriangle(first, third, fourth);
    }

    private void DrawResourceTerrainHighlight(Matrix world)
    {
        EnsureResourceHighlightGeometry(world);
        if (_resourceHighlightAlpha <= 0) return;
        var effect = _resourceHighlightEffect;
        effect.Projection = _effect.Projection;
        effect.World = Matrix.Identity; // Cached in screen space: constant pixel widths at any resolution.
        foreach (var (terrain, meshes) in _resourceHighlightMeshes)
        {
            float strength = ResourceTerrainStrength(terrain);
            if (strength <= 0) continue;
            effect.Alpha = strength * ResourceTerrainDimming;
            meshes.Desert?.Draw(_graphicsDevice, effect);
            effect.Alpha = strength;
            meshes.Glow?.Draw(_graphicsDevice, effect);
        }
    }

    private void DrawResourceTerrainContours()
    {
        if (_resourceHighlightAlpha <= 0) return;
        var effect = _resourceHighlightEffect;
        effect.Projection = _effect.Projection;
        effect.World = Matrix.Identity;
        foreach (var (terrain, meshes) in _resourceHighlightMeshes)
        {
            float strength = ResourceTerrainStrength(terrain);
            if (strength <= 0) continue;
            effect.Alpha = strength;
            meshes.Rim?.Draw(_graphicsDevice, effect);
        }
    }

    private void DrawResourceHudItem(PlayerSnapshot player, int index, string icon)
    {
        float pulse = ProductionEase(_productionHudPulse[index] / ProductionTiming.Pulse);
        float strength = Math.Max(_resourceHighlightWeights[index], pulse);
        var bounds = ResourceIconBounds(index);
        if (strength > 0)
        {
            var glowBounds = bounds;
            glowBounds.Inflate(18, 12);
            _spriteBatch.Draw(_resourceHudGlow, glowBounds, ResourceGlowColor * (.65f * strength));
            _spriteBatch.Draw(_resourceHudGlow, ResourceCountBounds(index), ResourceGlowColor * (.22f * strength));
        }
        Art(icon, bounds);
        // Alpha zero intentionally adds a small amount of the original painted icon's RGB,
        // without changing its silhouette, size, saturation or the SpriteBatch blend state.
        if (strength > 0) Art(icon, bounds, new Color(40, 32, 20, 0) * strength);
        var countBounds = ResourceCountBounds(index);
        float countScale = MathHelper.Lerp(1, ProductionTiming.CountScale, pulse);
        var font = _numberFontSystem.GetFont(36 * 1.18f);
        string text = (_productionInitialized ? _displayedResources[index] : player.Resource(Resources[index].Type)).ToString();
        Vector2 size = font.MeasureString(text);
        float fit = Math.Min(1, Math.Min(countBounds.Width / size.X, countBounds.Height / size.Y));
        Vector2 anchor = new(countBounds.X + size.X * fit / 2, countBounds.Center.Y);
        _spriteBatch.DrawString(font, text, anchor, Color.Lerp(Ivory, ResourceGlowColor, strength),
            0, size / 2, new Vector2(fit * countScale));
    }

    private void DrawResourceProductionTooltip()
    {
        if (_hoveredResource is not { } resource || !CanShowResourceHighlight) return;
        int index = Array.FindIndex(Resources, entry => entry.Type == resource);
        string text = resource switch
        {
            ResourceType.Meat => "Холмы производят мясо",
            ResourceType.Bone => "Равнины производят кости",
            ResourceType.Flint => "Горы производят кремень",
            ResourceType.Hides => "Леса производят шкуры",
            _ => string.Empty
        };
        var slot = ResourceSlotBounds(index);
        var tooltip = new Rectangle(Math.Clamp(slot.Center.X - 180, ResourcePanelBounds.Left,
            ResourcePanelBounds.Right - 360), ResourcePanelBounds.Top - 50, 360, 44);
        float alpha = _resourceHighlightWeights[index];
        Art("dock", tooltip, Color.White * alpha);
        tooltip.Inflate(-18, -5);
        CenteredLabel(text, tooltip, 23, Ivory * alpha);
    }

    private void DisposeResourceHighlightMeshes()
    {
        foreach (var (rim, glow, desert) in _resourceHighlightMeshes.Values)
        {
            rim?.Dispose();
            glow?.Dispose();
            desert?.Dispose();
        }
        _resourceHighlightMeshes.Clear();
        _resourceHighlightHexStates.Clear();
    }

    private void UnloadResourceHighlight()
    {
        DisposeResourceHighlightMeshes();
        _resourceHighlightEffect?.Dispose();
        _resourceHudGlow?.Dispose();
    }
}
