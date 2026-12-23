using FontStashSharp;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using System.Collections.Concurrent;

namespace GameClient;

internal sealed class AchievementToastOverlay : IDisposable
{
    private const float DesignWidth = 1920f;
    private const float DesignHeight = 1080f;
    private const float SlideInSeconds = 0.42f;
    private const float HoldSeconds = 4.20f;
    private const float SlideOutSeconds = 0.52f;
    private const float TotalSeconds = SlideInSeconds + HoldSeconds + SlideOutSeconds;

    private static readonly Color Ivory = new(246, 232, 200);
    private static readonly Color MinecraftGold = new(255, 218, 86);
    private static readonly Color ToastGoldBorder = new(238, 186, 88);
    private static readonly Color MutedCream = new(214, 198, 170);

    private readonly GraphicsDevice _graphicsDevice;
    private readonly SpriteBatch _spriteBatch;
    private readonly FontSystem _fontSystem;
    private readonly Texture2D _pixel;
    private readonly Texture2D _softShadow;
    private readonly Texture2D _frame;
    private readonly Dictionary<string, Texture2D> _icons = new(StringComparer.OrdinalIgnoreCase);

    private readonly ConcurrentQueue<AchievementUnlockedEvent> _queue = new();
    private AchievementUnlockedEvent? _active;
    private float _elapsed;

    public AchievementToastOverlay(GraphicsDevice graphicsDevice)
    {
        _graphicsDevice = graphicsDevice;
        _spriteBatch = new SpriteBatch(graphicsDevice);

        string paintedDir = System.IO.Path.Combine(AppContext.BaseDirectory, "assets", "painted");
        _fontSystem = new FontSystem();
        _fontSystem.AddFont(File.ReadAllBytes(System.IO.Path.Combine(paintedDir, "Alegreya-Bold.ttf")));

        _pixel = new Texture2D(graphicsDevice, 1, 1);
        _pixel.SetData(new[] { Color.White });
        _softShadow = CreateSoftShadowTexture(graphicsDevice, 96, 32);
        _frame = Texture2D.FromFile(graphicsDevice,
            System.IO.Path.Combine(paintedDir, "action-dialog-frame.png"),
            DefaultColorProcessors.PremultiplyAlpha);

        foreach (string iconFile in new[] { "spear.png", "portrait-red.png", "portrait-yellow.png", "camp.png", "explore.png", "hide.png", "meat.png", "flint.png" })
        {
            string fullPath = System.IO.Path.Combine(paintedDir, iconFile);
            if (File.Exists(fullPath))
                _icons[iconFile] = Texture2D.FromFile(graphicsDevice, fullPath, DefaultColorProcessors.PremultiplyAlpha);
        }
    }

    public void Enqueue(AchievementUnlockedEvent achievement)
    {
        _queue.Enqueue(achievement);
    }

    public void Update(GameTime gameTime)
    {
        float dt = MathF.Min((float)gameTime.ElapsedGameTime.TotalSeconds, 0.05f);

        if (_active is null)
        {
            if (_queue.TryDequeue(out var next))
            {
                _active = next;
                _elapsed = 0f;
            }
            return;
        }

        _elapsed += dt;
        if (_elapsed >= TotalSeconds)
        {
            _active = _queue.TryDequeue(out var next) ? next : null;
            _elapsed = 0f;
        }
    }

    public void Draw()
    {
        if (_active is not { } item) return;

        var visual = AchievementPresentation.Describe(item);

        // Compute slide-in / hold / slide-out offset and opacity.
        float slideFactor;
        float alpha;
        if (_elapsed < SlideInSeconds)
        {
            float t = Math.Clamp(_elapsed / SlideInSeconds, 0f, 1f);
            float easeOut = 1f - MathF.Pow(1f - t, 3f);
            slideFactor = 1f - easeOut;
            alpha = MathF.Min(1f, t * 2.2f);
        }
        else if (_elapsed < SlideInSeconds + HoldSeconds)
        {
            slideFactor = 0f;
            alpha = 1f;
        }
        else
        {
            float t = Math.Clamp((_elapsed - SlideInSeconds - HoldSeconds) / SlideOutSeconds, 0f, 1f);
            float easeIn = t * t * t;
            slideFactor = easeIn;
            alpha = 1f - easeIn;
        }

        const int toastWidth = 468;
        const int toastHeight = 114;
        const int restX = (int)DesignWidth - toastWidth - 22;
        const int restY = 112;
        int x = restX + (int)MathF.Round(slideFactor * (toastWidth + 44));
        var box = new Rectangle(x, restY, toastWidth, toastHeight);

        var viewport = _graphicsDevice.Viewport;
        float scale = Math.Min(viewport.Width / DesignWidth, viewport.Height / DesignHeight);
        float hiDpiRaster = Math.Max(1f, scale);
        var transform = Matrix.CreateScale(scale, scale, 1f) * Matrix.CreateTranslation(
            (viewport.Width - DesignWidth * scale) / 2f,
            (viewport.Height - DesignHeight * scale) / 2f,
            0f);

        _spriteBatch.Begin(transformMatrix: transform, samplerState: SamplerState.LinearClamp);

        float pulse = 0.5f + 0.5f * MathF.Sin(_elapsed * 5.2f);
        bool secret = visual.IsSecret;
        Color accentBorder = secret ? new Color(204, 128, 255) : ToastGoldBorder;
        Color headerColor = secret ? new Color(230, 162, 255) : MinecraftGold;
        Color badgeBg = secret ? new Color(64, 34, 84) : new Color(76, 56, 26);
        Color badgeRim = secret ? new Color(224, 152, 255) : new Color(255, 214, 108);
        Color timerColor = secret ? new Color(198, 126, 255) : new Color(142, 214, 100);

        // Soft drop shadow + subtle arrival glow.
        DrawSoftShadow(box, spread: 24, offsetX: 0, offsetY: 10, new Color(5, 4, 3) * (0.70f * alpha));
        DrawSoftShadow(box, spread: 14, offsetX: 0, offsetY: 0, accentBorder * ((0.22f + 0.16f * pulse) * alpha));

        // 9-slice carved frame + Minecraft-style beveled rim.
        DrawFrameNineSlice(box, border: 20, Color.White * alpha);
        DrawOutline(box, 2, accentBorder * (0.92f * alpha));
        DrawOutline(new Rectangle(box.X + 2, box.Y + 2, box.Width - 4, box.Height - 4), 1,
            new Color(255, 240, 198) * (0.28f * alpha));

        // Left Minecraft-style square badge + icon.
        var badge = new Rectangle(box.X + 20, box.Y + 22, 70, 70);
        DrawSoftShadow(badge, spread: 10, offsetX: 0, offsetY: 0, headerColor * ((0.25f + 0.18f * pulse) * alpha));
        _spriteBatch.Draw(_pixel, badge, badgeBg * alpha);
        DrawOutline(badge, 3, badgeRim * alpha);
        _spriteBatch.Draw(_pixel, new Rectangle(badge.X + 4, badge.Y + 4, badge.Width - 8, badge.Height - 8),
            Color.Black * (0.22f * alpha));

        if (_icons.TryGetValue(visual.PaintedIconFile, out var iconTex) ||
            _icons.TryGetValue("spear.png", out iconTex))
        {
            _spriteBatch.Draw(iconTex, new Rectangle(badge.X + 9, badge.Y + 9, 52, 52), Color.White * alpha);
        }

        // Text lines: Minecraft gold/purple header + bold achievement title + short description.
        int textX = badge.Right + 16;
        int textWidth = box.Right - textX - 20;

        DrawFittedText(secret ? "Секретное достижение!" : "Достижение получено!",
            new Rectangle(textX, box.Y + 15, textWidth, 28), 21, headerColor * alpha, hiDpiRaster);
        DrawFittedText(visual.Title, new Rectangle(textX, box.Y + 43, textWidth, 32), 26,
            Ivory * alpha, hiDpiRaster);
        if (!string.IsNullOrWhiteSpace(visual.Description))
        {
            DrawFittedText(visual.Description, new Rectangle(textX, box.Y + 74, textWidth, 24), 18,
                MutedCream * alpha, hiDpiRaster);
        }

        // Bottom timer bar inside the toast.
        float remaining = 1f - Math.Clamp(_elapsed / TotalSeconds, 0f, 1f);
        int barTrackW = box.Width - 36;
        int barFillW = (int)MathF.Round(barTrackW * remaining);
        var barTrack = new Rectangle(box.X + 18, box.Bottom - 10, barTrackW, 4);
        _spriteBatch.Draw(_pixel, barTrack, Color.Black * (0.45f * alpha));
        if (barFillW > 0)
            _spriteBatch.Draw(_pixel, new Rectangle(barTrack.X, barTrack.Y, barFillW, barTrack.Height),
                timerColor * (0.90f * alpha));

        _spriteBatch.End();
    }

    private void DrawFittedText(string text, Rectangle bounds, float fontSize, Color color, float rasterScale)
    {
        if (string.IsNullOrEmpty(text)) return;
        var font = _fontSystem.GetFont(fontSize * 1.18f * rasterScale);
        var size = font.MeasureString(text) / rasterScale;
        float fit = Math.Min(1f, Math.Min(bounds.Width / Math.Max(1f, size.X), bounds.Height / Math.Max(1f, size.Y)));
        var pos = new Vector2(bounds.X, bounds.Y + (bounds.Height - size.Y * fit) / 2f);
        var shadow = new Color(8, 6, 5) * (0.75f * (color.A / 255f));
        var drawScale = new Vector2(fit / rasterScale);
        _spriteBatch.DrawString(font, text, pos + new Vector2(1f, 2f), shadow, scale: drawScale);
        _spriteBatch.DrawString(font, text, pos, color, scale: drawScale);
    }

    private void DrawFrameNineSlice(Rectangle bounds, int border, Color tint)
    {
        const int srcBorder = 92;
        int b = Math.Min(border, Math.Min(bounds.Width / 2, bounds.Height / 2));
        for (int row = 0; row < 3; row++)
        for (int col = 0; col < 3; col++)
        {
            int sx = col == 2 ? _frame.Width - srcBorder : col * srcBorder;
            int sy = row == 2 ? _frame.Height - srcBorder : row * srcBorder;
            var src = new Rectangle(sx, sy,
                col == 1 ? _frame.Width - 2 * srcBorder : srcBorder,
                row == 1 ? _frame.Height - 2 * srcBorder : srcBorder);
            int dx = col == 2 ? bounds.Right - b : bounds.X + col * b;
            int dy = row == 2 ? bounds.Bottom - b : bounds.Y + row * b;
            var dst = new Rectangle(dx, dy,
                col == 1 ? Math.Max(0, bounds.Width - 2 * b) : b,
                row == 1 ? Math.Max(0, bounds.Height - 2 * b) : b);
            if (dst.Width > 0 && dst.Height > 0)
                _spriteBatch.Draw(_frame, dst, src, tint);
        }
    }

    private void DrawSoftShadow(Rectangle rect, int spread, int offsetX, int offsetY, Color color)
    {
        var dest = new Rectangle(
            rect.X - spread + offsetX,
            rect.Y - spread + offsetY,
            rect.Width + 2 * spread,
            rect.Height + 2 * spread);
        const int srcBorder = 32;
        int b = Math.Min(spread, Math.Min(dest.Width / 2, dest.Height / 2));

        for (int row = 0; row < 3; row++)
        for (int col = 0; col < 3; col++)
        {
            int sx = col == 2 ? _softShadow.Width - srcBorder : col * srcBorder;
            int sy = row == 2 ? _softShadow.Height - srcBorder : row * srcBorder;
            var src = new Rectangle(sx, sy,
                col == 1 ? _softShadow.Width - 2 * srcBorder : srcBorder,
                row == 1 ? _softShadow.Height - 2 * srcBorder : srcBorder);
            int dx = col == 2 ? dest.Right - b : dest.X + col * b;
            int dy = row == 2 ? dest.Bottom - b : dest.Y + row * b;
            var dst = new Rectangle(dx, dy,
                col == 1 ? Math.Max(0, dest.Width - 2 * b) : b,
                row == 1 ? Math.Max(0, dest.Height - 2 * b) : b);
            if (dst.Width > 0 && dst.Height > 0)
                _spriteBatch.Draw(_softShadow, dst, src, color);
        }
    }

    private void DrawOutline(Rectangle rect, int thickness, Color color)
    {
        _spriteBatch.Draw(_pixel, new Rectangle(rect.Left, rect.Top, rect.Width, thickness), color);
        _spriteBatch.Draw(_pixel, new Rectangle(rect.Left, rect.Bottom - thickness, rect.Width, thickness), color);
        _spriteBatch.Draw(_pixel, new Rectangle(rect.Left, rect.Top + thickness, thickness, Math.Max(0, rect.Height - 2 * thickness)), color);
        _spriteBatch.Draw(_pixel, new Rectangle(rect.Right - thickness, rect.Top + thickness, thickness, Math.Max(0, rect.Height - 2 * thickness)), color);
    }

    private static Texture2D CreateSoftShadowTexture(GraphicsDevice device, int size, int radius)
    {
        var tex = new Texture2D(device, size, size);
        var pixels = new Color[size * size];
        float minInner = radius;
        float maxInner = size - radius;

        for (int y = 0; y < size; y++)
        for (int x = 0; x < size; x++)
        {
            float px = x + 0.5f;
            float py = y + 0.5f;
            float dx = MathF.Max(0f, MathF.Max(minInner - px, px - maxInner));
            float dy = MathF.Max(0f, MathF.Max(minInner - py, py - maxInner));
            float dist = MathF.Sqrt(dx * dx + dy * dy) / radius;
            float t = MathHelper.Clamp(1f - dist, 0f, 1f);
            float alpha = t * t * t;
            pixels[y * size + x] = new Color(alpha, alpha, alpha, alpha);
        }

        tex.SetData(pixels);
        return tex;
    }

    public void Dispose()
    {
        _spriteBatch.Dispose();
        _fontSystem.Dispose();
        _pixel.Dispose();
        _softShadow.Dispose();
        _frame.Dispose();
        foreach (var icon in _icons.Values) icon.Dispose();
        _icons.Clear();
    }
}
