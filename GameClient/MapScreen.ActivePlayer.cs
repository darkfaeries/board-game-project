using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace GameClient;

public partial class MapScreen
{
    private const float ActivePlayerPulsePeriod = 2.8f;
    private const float ActivePlayerMinOpacity = 0.85f;
    private const float ActivePlayerMaxOpacity = 1.55f;
    // Four HUD pixels on either side leave a gap between neighbouring cards.
    private const int ActivePlayerGlowPadding = 6;
    private static readonly Color ActivePlayerGold = new(255, 208, 128);
    private static readonly Color ActivePlayerGlow = new(217, 154, 64);
    private static readonly Color ActivePlayerText = new(255, 240, 204);
    private readonly Dictionary<string, (Texture2D Rim, Texture2D Glow)> _activePlayerMasks = new();
    private float _activePlayerPulseSeconds;

    private float ActivePlayerIntensity => MathHelper.Lerp(ActivePlayerMinOpacity, ActivePlayerMaxOpacity,
        .5f + .5f * MathF.Sin(MathHelper.TwoPi * _activePlayerPulseSeconds / ActivePlayerPulsePeriod));

    private void LoadActivePlayerHighlight()
    {
        // Generate once at HUD design resolution. The masks follow each painted
        // asset's alpha silhouette, including its rope knots and irregular wood.
        _activePlayerMasks.Add("dock", CreateActivePlayerMasks(_art["dock"], 280, 96, true));
        foreach (string key in new[] { "portrait-blue", "portrait-green", "portrait-yellow", "portrait-red" })
            _activePlayerMasks.Add(key, CreateActivePlayerMasks(_art[key], 80, 80, false));
    }

    private (Texture2D Rim, Texture2D Glow) CreateActivePlayerMasks(Texture2D source,
        int width, int height, bool brightenWood)
    {
        var pixels = new Color[source.Width * source.Height];
        source.GetData(pixels);
        var alpha = new float[width * height];
        // Area-average alpha so fine painted edges survive HUD downscaling.
        for (int y = 0; y < height; y++)
        for (int x = 0; x < width; x++)
        {
            int left = x * source.Width / width, right = (x + 1) * source.Width / width;
            int top = y * source.Height / height, bottom = (y + 1) * source.Height / height;
            float sum = 0;
            for (int sy = top; sy < bottom; sy++)
            for (int sx = left; sx < right; sx++) sum += pixels[sy * source.Width + sx].A / 255f;
            alpha[y * width + x] = sum / ((right - left) * (bottom - top));
        }

        float Alpha(int x, int y) => x < 0 || y < 0 || x >= width || y >= height
            ? 0f : alpha[y * width + x];
        const int radius = 9;
        int padding = ActivePlayerGlowPadding;
        int glowWidth = width + padding * 2, glowHeight = height + padding * 2;
        var rim = new Color[width * height];
        var glow = new Color[glowWidth * glowHeight];
        for (int y = -padding; y < height + padding; y++)
        for (int x = -padding; x < width + padding; x++)
        {
            float a = Alpha(x, y);
            bool inside = a >= .5f;
            float distance = radius;
            for (int dy = -radius; dy <= radius; dy++)
            for (int dx = -radius; dx <= radius; dx++)
            {
                if ((Alpha(x + dx, y + dy) >= .5f) == inside) continue;
                distance = Math.Min(distance, MathF.Sqrt(dx * dx + dy * dy));
            }
            if (x >= 0 && y >= 0 && x < width && y < height)
            {
                float edge = inside ? Math.Clamp(2f - distance, 0f, 1f) : 0f;
                float wood = brightenWood && inside ? .20f * Math.Clamp(1f - distance / radius, 0f, 1f) : 0f;
                // Premultiplied white: all subsequent SpriteBatch tints preserve alpha.
                rim[y * width + x] = Color.White * (a * (.70f * edge + wood));
            }
            float falloff = Math.Clamp(1f - distance / padding, 0f, 1f);
            glow[(y + padding) * glowWidth + x + padding] =
                Color.White * ((1f - a) * MathF.Pow(falloff, 1.5f) * 1.9f);
        }

        var rimTexture = new Texture2D(_graphicsDevice, width, height);
        rimTexture.SetData(rim);
        var glowTexture = new Texture2D(_graphicsDevice, glowWidth, glowHeight);
        glowTexture.SetData(glow);
        return (rimTexture, glowTexture);
    }

    private void DrawActivePlayerOuterGlow(Rectangle cardBounds, float intensity)
    {
        cardBounds.Inflate(ActivePlayerGlowPadding, ActivePlayerGlowPadding);
        _spriteBatch.Draw(_activePlayerMasks["dock"].Glow, cardBounds, ActivePlayerGlow * intensity);
    }

    private void DrawActivePlayerHighlight(Rectangle cardBounds, Rectangle portraitBounds,
        string portrait, float intensity)
    {
        _spriteBatch.Draw(_activePlayerMasks["dock"].Rim, cardBounds, ActivePlayerGold * intensity);
    }
    private void UnloadActivePlayerHighlight()
    {
        foreach (var (rim, glow) in _activePlayerMasks.Values)
        {
            rim.Dispose();
            glow.Dispose();
        }
        _activePlayerMasks.Clear();
    }
}
