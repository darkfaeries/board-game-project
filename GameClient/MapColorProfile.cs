using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace GameClient;

/// <summary>Display-referred illustration grading. Applied once to each original mip, never in Draw.</summary>
public sealed class MapColorProfile
{
    public float Contrast { get; set; } = 1f;
    public float Saturation { get; set; } = 1f;
    public float Brightness { get; set; }
    public float Gamma { get; set; } = 1f;
    /// <summary>Red/blue gain, -1 (cool) to +1 (warm); not a physical Kelvin estimate.</summary>
    public float Temperature { get; set; }
    public float Shadows { get; set; }
    public float Highlights { get; set; }
    public float LocalContrast { get; set; }
    public float Sharpness { get; set; } = .2f;
    public float NeutralizeGreenFringe { get; set; }
    public float MipLodBias { get; set; } = -.35f;
    public TextureFilter Filter { get; set; } = TextureFilter.Linear;
    public int MaxAnisotropy { get; set; } = 8;
    /// <summary>Monotonic (input luma, output luma) knots in [0,1], fitted to masked reference percentiles.</summary>
    public Vector2[] ToneCurve { get; set; } = new[] { Vector2.Zero, Vector2.One };

    public MapColorProfile Clone()
    {
        var copy = (MapColorProfile)MemberwiseClone();
        copy.ToneCurve = ToneCurve.ToArray();
        return copy;
    }
}
