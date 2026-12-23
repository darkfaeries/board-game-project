using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace GameClient;

/// <summary>Load-time masked dyeing; cached sprites have neutral decoration and premultiplied mips.</summary>
internal sealed class CounterTextureSet : IDisposable
{
    private const int CacheSize = 256;
    private readonly Dictionary<Color, Texture2D> _textures = new();
    public Texture2D this[Color color] => _textures[color];

    public CounterTextureSet(GraphicsDevice device, string path, IEnumerable<Color> colors)
    {
        string maskPath = System.IO.Path.Combine(System.IO.Path.GetDirectoryName(path)!,
            System.IO.Path.GetFileNameWithoutExtension(path) + "_Mask.png");
        if (!File.Exists(path))
            throw new FileNotFoundException($"Missing game-piece asset: {path}. Copy assets/counters with the client.", path);

        // Explicit no-op processors: dye straight RGB, then premultiply exactly once.
        using var source = Texture2D.FromFile(device, path, _ => { });
        var pixels = new Color[source.Width * source.Height];
        source.GetData(pixels);

        // A piece without a mask uses its full silhouette, preserving shading and alpha.
        Color[]? weights = null;
        if (File.Exists(maskPath))
        {
            using var mask = Texture2D.FromFile(device, maskPath, _ => { });
            if (mask.Width != source.Width || mask.Height != source.Height)
                throw new InvalidDataException($"Counter mask must match {path}: {maskPath}.");
            weights = new Color[pixels.Length];
            mask.GetData(weights);
        }
        Rectangle bounds = VisibleBounds(pixels, source.Width, source.Height);
        try
        {
            foreach (Color color in colors.Distinct())
            {
                var dyed = new Color[pixels.Length];
                for (int i = 0; i < pixels.Length; i++)
                    dyed[i] = Dye(pixels[i], weights?[i].R ?? byte.MaxValue, color);
                _textures.Add(color, CreateTexture(device, dyed, source.Width, bounds));
            }
        }
        catch { Dispose(); throw; }
    }

    public static Texture2D LoadOriginal(GraphicsDevice device, string path)
    {
        using var source = Texture2D.FromFile(device, path, _ => { });
        var pixels = new Color[source.Width * source.Height];
        source.GetData(pixels);
        var bounds = VisibleBounds(pixels, source.Width, source.Height);
        for (int i = 0; i < pixels.Length; i++)
            pixels[i] = Color.FromNonPremultiplied(pixels[i].ToVector4());
        return CreateTexture(device, pixels, source.Width, bounds);
    }

    internal static Color Dye(Color source, byte mask, Color playerColor)
    {
        Vector3 rgb = new(source.R / 255f, source.G / 255f, source.B / 255f);
        float light = Vector3.Dot(rgb, new Vector3(.2126f, .7152f, .0722f));
        // Preserve the stone's luminance texture, including light relief and dark cuts.
        Vector3 dye = playerColor.ToVector3() * (light / .85f)
            + new Vector3(Math.Max(0f, light - .82f) * .6f);
        rgb = Vector3.Lerp(rgb, Vector3.Clamp(dye, Vector3.Zero, Vector3.One), mask / 255f);
        float alpha = source.A / 255f;
        return new Color(new Vector4(rgb * alpha, alpha));
    }

    private static Rectangle VisibleBounds(Color[] pixels, int width, int height)
    {
        int left = width, top = height, right = -1, bottom = -1;
        for (int y = 0; y < height; y++)
        for (int x = 0; x < width; x++)
        {
            // These source PNGs contain stray near-transparent pixels outside the artwork.
            if (pixels[y * width + x].A < 8) continue;
            left = Math.Min(left, x); top = Math.Min(top, y);
            right = Math.Max(right, x); bottom = Math.Max(bottom, y);
        }
        if (right < left) throw new InvalidDataException("Game-piece texture contains no visible artwork.");
        return new Rectangle(left, top, right - left + 1, bottom - top + 1);
    }

    private static Texture2D CreateTexture(GraphicsDevice device, Color[] pixels, int width, Rectangle bounds)
    {
        // A square transparent canvas preserves aspect and centers the VISIBLE artwork,
        // not the asymmetric transparent margins of the supplied PNG.
        float fit = (CacheSize - 4f) / Math.Max(bounds.Width, bounds.Height);
        int w = Math.Max(1, (int)MathF.Round(bounds.Width * fit));
        int h = Math.Max(1, (int)MathF.Round(bounds.Height * fit));
        var fitted = new Color[CacheSize * CacheSize];
        for (int y = 0; y < h; y++)
        for (int x = 0; x < w; x++)
        {
            float left = bounds.X + (float)x * bounds.Width / w;
            float right = bounds.X + (float)(x + 1) * bounds.Width / w;
            float top = bounds.Y + (float)y * bounds.Height / h;
            float bottom = bounds.Y + (float)(y + 1) * bounds.Height / h;
            Vector4 sum = Vector4.Zero;
            for (int sy = (int)top; sy < MathF.Ceiling(bottom); sy++)
            for (int sx = (int)left; sx < MathF.Ceiling(right); sx++)
            {
                float weight = (Math.Min(sx + 1, right) - Math.Max(sx, left)) *
                    (Math.Min(sy + 1, bottom) - Math.Max(sy, top));
                sum += pixels[sy * width + sx].ToVector4() * weight;
            }
            fitted[(y + (CacheSize - h) / 2) * CacheSize + x + (CacheSize - w) / 2] =
                new Color(sum / ((right - left) * (bottom - top)));
        }

        var texture = new Texture2D(device, CacheSize, CacheSize, true, SurfaceFormat.Color);
        try
        {
            int size = CacheSize;
            for (int level = 0; level < texture.LevelCount; level++)
            {
                texture.SetData(level, null, fitted, 0, fitted.Length);
                if (size == 1) break;
                int next = size / 2;
                var mip = new Color[next * next];
                for (int y = 0; y < next; y++)
                for (int x = 0; x < next; x++)
                {
                    int i = y * 2 * size + x * 2;
                    mip[y * next + x] = new Color((fitted[i].ToVector4() + fitted[i + 1].ToVector4() +
                        fitted[i + size].ToVector4() + fitted[i + size + 1].ToVector4()) / 4f);
                }
                fitted = mip; size = next;
            }
            return texture;
        }
        catch { texture.Dispose(); throw; }
    }

    public void Dispose()
    {
        foreach (var texture in _textures.Values) texture.Dispose();
        _textures.Clear();
    }
}
