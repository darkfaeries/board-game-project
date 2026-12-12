using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace GameClient;

/// <summary>Apply changes on the game thread with MapScreen.ApplyRenderSettings.</summary>
public sealed class MapRenderSettings
{
    public bool EnableEnhancements { get; set; } = true;
    public bool EnableMipmaps { get; set; } = true;
    public bool EnableColorCorrection { get; set; } = true;
    public bool EnableSharpening { get; set; } = true;
    public bool UseIndividualProfiles { get; set; } = true;
    public MapColorProfile Forest { get; set; } = new()
    {
        Saturation = .894f, Temperature = .073f, LocalContrast = .03f, Sharpness = .16f,
        ToneCurve = new[] { new Vector2(0, 0), new(.07993f, .05500f), new(.12453f, .14000f),
            new(.18735f, .21300f), new(.31886f, .29085f), new(.47795f, .45323f),
            new(.63321f, .58200f), new(.77510f, .70400f), new(1, 1) }
    };
    public MapColorProfile Hills { get; set; } = new()
    {
        Saturation = .895f, Temperature = -.323f, LocalContrast = .04f, Sharpness = .16f,
        ToneCurve = new[] { new Vector2(0, 0), new(.23617f, .18000f), new(.29159f, .26988f),
            new(.40001f, .36287f), new(.55271f, .52500f), new(.65735f, .66700f),
            new(.71283f, .72800f), new(.76236f, .80600f), new(1, 1) }
    };
    public MapColorProfile Plains { get; set; } = new()
    {
        Saturation = .802f, Temperature = .750f, LocalContrast = .08f, Sharpness = .16f,
        ToneCurve = new[] { new Vector2(0, 0), new(.46818f, .26818f), new(.54764f, .37766f),
            new(.59465f, .48847f), new(.64042f, .57156f), new(.68158f, .63532f),
            new(.71791f, .68900f), new(.76320f, .77100f), new(1, 1) }
    };
    public MapColorProfile Mountains { get; set; } = new()
    {
        Saturation = .912f, Temperature = .257f, LocalContrast = .04f, Sharpness = .16f, MipLodBias = -.25f,
        ToneCurve = new[] { new Vector2(0, 0), new(.17338f, .09500f), new(.21753f, .17231f),
            new(.28809f, .23608f), new(.44768f, .33162f), new(.65378f, .55200f),
            new(.85333f, .66000f), new(.90000f, .73000f), new(.95327f, .93200f), new(.98000f, .98500f), new(1, 1) }
    };
    public MapColorProfile Route { get; set; } = new()
    {
        Saturation = .90f, Gamma = 1.10f, LocalContrast = .08f, Sharpness = .24f, NeutralizeGreenFringe = .85f,
        Filter = TextureFilter.Anisotropic, MipLodBias = -.5f,
        ToneCurve = new[] { new Vector2(0, 0), new(.35f, .41f), new(.50f, .70f),
            new(.58f, .81f), new(.67f, .90f), new(.8f, .96f), new(1, 1) }
    };
    // Original shared controls remain available for reproducing the pre-reference renderer.
    // Set UseIndividualProfiles=false to use these instead of the profiles above.
    public float TerrainContrast { get; set; } = 1.10f;
    public float TerrainSaturation { get; set; } = 1.05f;
    public float TerrainSharpness { get; set; } = .20f;
    public float TerrainBrightness { get; set; }
    public float TerrainGamma { get; set; } = 1f;
    public float TerrainMipLodBias { get; set; } = -.5f;
    public TextureFilter TerrainFilter { get; set; } = TextureFilter.Linear;
    public float RouteContrast { get; set; } = 1.15f;
    public float RouteSaturation { get; set; } = 1.00f;
    public float RouteSharpness { get; set; } = .25f;
    public float RouteBrightness { get; set; }
    public float RouteGamma { get; set; } = 1f;
    public float RouteMipLodBias { get; set; } = -.5f;
    public TextureFilter RouteFilter { get; set; } = TextureFilter.Anisotropic;
    public int RouteMaxAnisotropy { get; set; } = 8;

    internal MapColorProfile Profile(TerrainType? terrain, bool route)
    {
        if (UseIndividualProfiles)
            return route ? Route : terrain switch
            {
                TerrainType.Forest => Forest, TerrainType.Hills => Hills,
                TerrainType.Plains => Plains, TerrainType.Mountains => Mountains,
                _ => new MapColorProfile()
            };
        return new MapColorProfile
        {
            Contrast = route ? RouteContrast : TerrainContrast,
            Saturation = route ? RouteSaturation : TerrainSaturation,
            Brightness = route ? RouteBrightness : TerrainBrightness,
            Gamma = route ? RouteGamma : TerrainGamma,
            Sharpness = route ? RouteSharpness : TerrainSharpness
        };
    }

    public MapRenderSettings Clone()
    {
        var copy = (MapRenderSettings)MemberwiseClone();
        copy.Forest = Forest.Clone();
        copy.Hills = Hills.Clone();
        copy.Plains = Plains.Clone();
        copy.Mountains = Mountains.Clone();
        copy.Route = Route.Clone();
        return copy;
    }
}
