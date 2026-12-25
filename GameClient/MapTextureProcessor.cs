using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace GameClient;

internal static class MapTextureProcessor
{
    public static Texture2D Load(GraphicsDevice device, string path, MapRenderSettings settings, bool route,
        TerrainType? terrain = null)
    {
        using var source = Texture2D.FromFile(device, path, DefaultColorProcessors.PremultiplyAlpha);
        int width = source.Width, height = source.Height;
        var pixels = new Color[width * height];
        source.GetData(pixels);
        var texture = new Texture2D(device, width, height, settings.EnableMipmaps, SurfaceFormat.Color);
        if (terrain is null && Enum.TryParse<TerrainType>(System.IO.Path.GetFileNameWithoutExtension(path), true, out var type))
            terrain = type;
        var profile = settings.Profile(terrain, route);
        try
        {
            for (int level = 0; level < texture.LevelCount; level++)
            {
                // Derive mips from the ORIGINAL premultiplied pixels, not sharpened pixels.
                // Each mip gets a one-texel detail radius: approximately one screen pixel
                // at the GPU-selected LOD, rather than subpixel noise from the full-size PNG.
                var output = settings.EnableEnhancements ? Process(pixels, width, height, settings, profile) : pixels;
                texture.SetData(level, null, output, 0, output.Length);
                if (level + 1 == texture.LevelCount) break;
                int nextWidth = Math.Max(1, width / 2), nextHeight = Math.Max(1, height / 2);
                pixels = Downsample(pixels, width, height, nextWidth, nextHeight);
                width = nextWidth;
                height = nextHeight;
            }
            return texture;
        }
        catch { texture.Dispose(); throw; }
    }

    private static Color[] Downsample(Color[] pixels, int width, int height, int nextWidth, int nextHeight)
    {
        var result = new Color[nextWidth * nextHeight];
        // Area filter includes the last row/column of odd-sized PNGs as well.
        for (int y = 0; y < nextHeight; y++)
        for (int x = 0; x < nextWidth; x++)
        {
            float left = (float)x * width / nextWidth, right = (float)(x + 1) * width / nextWidth;
            float top = (float)y * height / nextHeight, bottom = (float)(y + 1) * height / nextHeight;
            Vector4 sum = Vector4.Zero;
            for (int sy = (int)top; sy < Math.Min(height, (int)MathF.Ceiling(bottom)); sy++)
            for (int sx = (int)left; sx < Math.Min(width, (int)MathF.Ceiling(right)); sx++)
            {
                float weight = (Math.Min(sx + 1, right) - Math.Max(sx, left)) *
                               (Math.Min(sy + 1, bottom) - Math.Max(sy, top));
                sum += pixels[sy * width + sx].ToVector4() * weight;
            }
            result[y * nextWidth + x] = new Color(sum / ((right - left) * (bottom - top)));
        }
        return result;
    }

    private static readonly Vector3 Luma = new(.2126f, .7152f, .0722f);

    private static Color[] Process(Color[] pixels, int width, int height, MapRenderSettings s, MapColorProfile profile)
    {
        float contrast = Math.Clamp(profile.Contrast, .5f, 2f);
        float saturation = Math.Clamp(profile.Saturation, 0f, 2f);
        float brightness = Math.Clamp(profile.Brightness, -.25f, .25f);
        float gamma = Math.Clamp(profile.Gamma, .5f, 2f);
        float temperature = Math.Clamp(profile.Temperature, -1, 1);
        float sharpness = s.EnableSharpening ? Math.Clamp(profile.Sharpness, 0f, .5f) : 0f;
        float localContrast = s.EnableSharpening ? Math.Clamp(profile.LocalContrast, 0, .4f) : 0;
        ValidateCurve(profile.ToneCurve);
        var colors = new Vector3[pixels.Length];
        for (int i = 0; i < pixels.Length; i++)
        {
            Vector4 p = pixels[i].ToVector4();
            Vector3 rgb = p.W > 0 ? new Vector3(p.X, p.Y, p.Z) / p.W : Vector3.Zero;
            if (s.EnableColorCorrection)
            {
                float luma = Vector3.Dot(rgb, Luma);
                rgb = new Vector3(luma) + (rgb - new Vector3(luma)) * saturation;
                if (!s.UseIndividualProfiles)
                {
                    // Keep the previous renderer exactly reproducible for A/B captures.
                    rgb = new Vector3(Curve(rgb.X, contrast, brightness, gamma),
                        Curve(rgb.Y, contrast, brightness, gamma), Curve(rgb.Z, contrast, brightness, gamma));
                }
                else
                {
                    // Source Route contains a painted green grass rim. Recolour its green hue
                    // towards sand, preserving the original alpha silhouette and dirt detail.
                    float green = Math.Clamp((rgb.Y - rgb.X + .015f) * 8, 0, 1) *
                        Math.Clamp(profile.NeutralizeGreenFringe, 0, 1);
                    rgb = Vector3.Lerp(rgb, new Vector3(luma * 1.30f, luma * .97f, luma * .55f), green);
                    rgb *= new Vector3(1 + .12f * temperature, 1, 1 - .12f * temperature);
                    float y = Math.Clamp(Vector3.Dot(rgb, Luma), 0, 1);
                    float target = Curve(y, contrast, brightness, gamma);
                    target = SampleCurve(profile.ToneCurve, target);
                    target = Math.Clamp(target + Math.Clamp(profile.Shadows, -.2f, .2f) * MathF.Pow(1-y, 3) +
                        Math.Clamp(profile.Highlights, -.2f, .2f) * y*y*y, 0, 1);
                    rgb *= target / Math.Max(y, .0001f);
                }
            }
            colors[i] = rgb;
        }

        var localLuma = localContrast > 0 ? BlurLuminance(colors, pixels, width, height) : null;
        var result = new Color[pixels.Length];
        for (int y = 0; y < height; y++)
        for (int x = 0; x < width; x++)
        {
            int i = y * width + x;
            Vector3 rgb = colors[i];
            if (sharpness > 0 && pixels[i].A > 0)
            {
                float center = Vector3.Dot(rgb, Luma), min = center, max = center;
                float sum = 0, weight = 0, coverage = 1;
                for (int dy = -1; dy <= 1; dy++)
                for (int dx = -1; dx <= 1; dx++)
                {
                    int n = Math.Clamp(y + dy, 0, height - 1) * width + Math.Clamp(x + dx, 0, width - 1);
                    float alpha = pixels[n].A / 255f;
                    float value = Vector3.Dot(colors[n], Luma);
                    float w = (dx == 0 ? 2 : 1) * (dy == 0 ? 2 : 1) * alpha;
                    sum += value * w;
                    weight += w;
                    coverage = Math.Min(coverage, alpha);
                    if (alpha > .5f) { min = Math.Min(min, value); max = Math.Max(max, value); }
                }
                float detail = center - sum / Math.Max(weight, .0001f);
                // Suppress noise and sharpening at transparent silhouettes. Limit output
                // to the local luminance range to prevent bright/dark ringing.
                float amount = Math.Clamp((Math.Abs(detail) - .008f) / .025f, 0f, 1f) * sharpness * coverage;
                float target = Math.Clamp(center + detail * amount, min, max);
                rgb += new Vector3(target - center);
            }
            if (localLuma is not null && pixels[i].A > 0)
            {
                float detail = Vector3.Dot(colors[i], Luma) - localLuma[i];
                float coverage = pixels[i].A / 255f;
                // Bounded wider-scale detail; never manufacture white/black ringing.
                float delta = Math.Clamp(detail * localContrast, -.025f, .025f) * coverage;
                rgb += new Vector3(delta);
            }
            float a = pixels[i].A / 255f;
            rgb = Vector3.Clamp(rgb, Vector3.Zero, Vector3.One) * a;
            result[i] = new Color(new Vector4(rgb, a));
        }
        return result;
    }

    private static void ValidateCurve(Vector2[] curve)
    {
        if (curve.Length < 2 || curve[0] != Vector2.Zero || curve[^1] != Vector2.One)
            throw new ArgumentException("ToneCurve must start at (0,0) and end at (1,1).");
        for (int i = 1; i < curve.Length; i++)
            if (curve[i].X <= curve[i-1].X || curve[i].Y < curve[i-1].Y ||
                curve[i].X > 1 || curve[i].Y > 1)
                throw new ArgumentException("ToneCurve must be monotonic in [0,1].");
    }

    private static float SampleCurve(Vector2[] curve, float value)
    {
        for (int i = 1; i < curve.Length; i++)
            if (value <= curve[i].X)
                return MathHelper.Lerp(curve[i-1].Y, curve[i].Y,
                    (value-curve[i-1].X)/(curve[i].X-curve[i-1].X));
        return 1;
    }

    private static float[] BlurLuminance(Vector3[] colors, Color[] pixels, int width, int height)
    {
        // Separable binomial radius 3, at the CURRENT mip's texel size.
        int[] kernel = { 1, 6, 15, 20, 15, 6, 1 };
        var horizontal = new Vector2[colors.Length];
        var result = new float[colors.Length];
        for (int y = 0; y < height; y++)
        for (int x = 0; x < width; x++)
        {
            Vector2 sum = Vector2.Zero;
            for (int dx = -3; dx <= 3; dx++)
            {
                int n = y * width + Math.Clamp(x+dx, 0, width-1);
                float weight = kernel[dx+3] * pixels[n].A / 255f;
                sum += new Vector2(Vector3.Dot(colors[n], Luma) * weight, weight);
            }
            horizontal[y*width+x] = sum;
        }
        for (int y = 0; y < height; y++)
        for (int x = 0; x < width; x++)
        {
            Vector2 sum = Vector2.Zero;
            for (int dy = -3; dy <= 3; dy++)
                sum += horizontal[Math.Clamp(y+dy, 0, height-1)*width+x] * kernel[dy+3];
            result[y*width+x] = sum.X / Math.Max(sum.Y, .0001f);
        }
        return result;
    }

    private static float Curve(float value, float contrast, float brightness, float gamma)
    {
        value = Math.Clamp(value, 0f, 1f);
        float a = MathF.Pow(value, contrast), b = MathF.Pow(1 - value, contrast);
        return MathF.Pow(Math.Clamp(a / Math.Max(a + b, .0001f) + brightness, 0f, 1f), 1 / gamma);
    }
}
