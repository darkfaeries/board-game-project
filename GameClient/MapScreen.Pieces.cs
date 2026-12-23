using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace GameClient;

public partial class MapScreen
{
    private const float CampSize = .90f;
    private const float ExplorerSize = .95f;
    private CounterTextureSet _campTextures = null!;
    private CounterTextureSet _explorerTextures = null!;

    private Texture2D _tigerTexture = null!;
    private Texture2D _neanderthalTexture = null!;

    private void LoadPieceTextures()
    {
        string directory = System.IO.Path.Combine(AppContext.BaseDirectory, "assets", "counters");
        var colors = Enum.GetValues<PlayerColor>().Select(PlayerColorToXna).ToArray();
        _campTextures = new CounterTextureSet(_graphicsDevice, System.IO.Path.Combine(directory, "Camp.png"), colors);
        try
        {
            _explorerTextures = new CounterTextureSet(_graphicsDevice,
                System.IO.Path.Combine(directory, "Explorer.png"), colors);
            _tigerTexture = CounterTextureSet.LoadOriginal(_graphicsDevice, System.IO.Path.Combine(directory, "Tiger.png"));
            _neanderthalTexture = CounterTextureSet.LoadOriginal(_graphicsDevice, System.IO.Path.Combine(directory, "Neanderthal.png"));
        }
        catch
        {
            _tigerTexture?.Dispose();
            _explorerTextures?.Dispose();
            _campTextures.Dispose();
            throw;
        }

        // Reuse the avatar's soft silhouette masks and palette, generated only at load time.
        Color sampleColor = colors[0];
        _activePlayerMasks.Add("camp", CreateActivePlayerMasks(_campTextures[sampleColor], 80, 80, false));
        _activePlayerMasks.Add("explorer", CreateActivePlayerMasks(_explorerTextures[sampleColor], 80, 80, false));
    }

    private void DrawCamp(Vector2 position, Color playerColor, bool isCurrentPlayer)
    {
        if (isCurrentPlayer) DrawPieceGlow("camp", position, CampSize);
        DrawPieceTexture(_campTextures[playerColor], position, CampSize);
    }

    private void DrawExplorer(Vector2 position, Color playerColor, bool isCurrentPlayer = false)
    {
        if (isCurrentPlayer) DrawPieceGlow("explorer", position, ExplorerSize);
        DrawPieceTexture(_explorerTextures[playerColor], position, ExplorerSize);
    }

    private void DrawPieceGlow(string key, Vector2 position, float size)
    {
        Texture2D glow = _activePlayerMasks[key].Glow;
        // Match DrawPieceTexture's 2px cache margin and keep the padded halo outside the artwork.
        float scale = size * (256f / 252f) / (glow.Width - 2f * ActivePlayerGlowPadding);
        _spriteBatch.Draw(glow, position, null, ResourceGlowColor * Math.Min(1f, ActivePlayerIntensity * 1.5f), 0f,
            new Vector2(glow.Width / 2f, glow.Height / 2f), scale, SpriteEffects.None, 0f);
    }

    private void DrawPieceTexture(Texture2D texture, Vector2 position, float size)
    {
        // The 256px cache has a 2px safety margin on each side of its longest axis.
        _spriteBatch.Draw(texture, position, null, Color.White, 0f,
            new Vector2(texture.Width / 2f, texture.Height / 2f), size / (texture.Width - 4f),
            SpriteEffects.None, 0f);
    }
}
