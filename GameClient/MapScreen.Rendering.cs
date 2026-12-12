using Microsoft.Xna.Framework.Graphics;

namespace GameClient;

public partial class MapScreen
{
    private MapRenderSettings _renderSettings = new();
    private SamplerState _terrainSampler = null!;
    private SamplerState _routeSampler = null!;
    private readonly Dictionary<TerrainType, SamplerState> _terrainProfileSamplers = new();
    public MapRenderSettings RenderSettings => _renderSettings.Clone();

    public void ApplyRenderSettings(MapRenderSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        var next = settings.Clone();
        if (_textureEffect is null) { _renderSettings = next; return; }
        var textures = new Dictionary<TerrainType, Texture2D>();
        Texture2D route;
        try
        {
            foreach (var terrain in _terrainTextures.Keys)
                textures[terrain] = MapTextureProcessor.Load(_graphicsDevice,
                    System.IO.Path.Combine(TileDirectory, $"{terrain}.png"), next, false, terrain);
            route = MapTextureProcessor.Load(_graphicsDevice,
                System.IO.Path.Combine(TileDirectory, "Route.png"), next, true);
        }
        catch
        {
            foreach (var texture in textures.Values) texture.Dispose();
            throw;
        }
        foreach (var texture in _terrainTextures.Values) texture.Dispose();
        _routeTexture?.Dispose();
        _terrainTextures = textures;
        _routeTexture = route;
        _renderSettings = next;
        // Alpha and dimensions are invariant; meshes and visible bounds stay unchanged.
        CreateMapSamplers();
    }

    private void CreateMapSamplers()
    {
        _terrainSampler?.Dispose();
        _routeSampler?.Dispose();
        foreach (var sampler in _terrainProfileSamplers.Values) sampler.Dispose();
        _terrainProfileSamplers.Clear();
        bool enabled = _renderSettings.EnableEnhancements;
        _terrainSampler = new SamplerState
        {
            Filter = enabled ? _renderSettings.TerrainFilter : TextureFilter.Linear,
            AddressU = TextureAddressMode.Clamp,
            AddressV = TextureAddressMode.Clamp,
            MipMapLevelOfDetailBias = enabled ? Math.Clamp(_renderSettings.TerrainMipLodBias, -1f, 1f) : 0f
        };
        if (enabled && _renderSettings.UseIndividualProfiles)
            foreach (var terrain in _terrainTextures.Keys)
                _terrainProfileSamplers[terrain] = ProfileSampler(_renderSettings.Profile(terrain, false));
        _routeSampler = enabled && _renderSettings.UseIndividualProfiles ? ProfileSampler(_renderSettings.Route) : new SamplerState
        {
            Filter = enabled ? _renderSettings.RouteFilter : TextureFilter.Linear,
            AddressU = TextureAddressMode.Clamp,
            AddressV = TextureAddressMode.Clamp,
            MaxAnisotropy = Math.Clamp(_renderSettings.RouteMaxAnisotropy, 1, 16),
            MipMapLevelOfDetailBias = enabled ? Math.Clamp(_renderSettings.RouteMipLodBias, -1f, 1f) : 0f
        };
    }

    private static SamplerState ProfileSampler(MapColorProfile profile) => new()
    {
        Filter = profile.Filter,
        AddressU = TextureAddressMode.Clamp,
        AddressV = TextureAddressMode.Clamp,
        MipMapLevelOfDetailBias = Math.Clamp(profile.MipLodBias, -1, 0),
        MaxAnisotropy = Math.Clamp(profile.MaxAnisotropy, 1, 16)
    };
}
