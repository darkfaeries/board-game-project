using System.Diagnostics;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace GameClient;

/// <summary>Offline, reproducible GPU captures; no server or changes to game state.</summary>
internal sealed class MapRenderComparison : Game
{
    private readonly string _directory;
    private readonly GraphicsDeviceManager _graphics;
    private MapScreen _map = null!;
    private readonly List<(string Name, MapRenderSettings Settings)> _cases = new();
    private int _case;
    private int _displayModeStep;
    private readonly Dictionary<Point, Color[]> _beforePixels = new();

    public MapRenderComparison(string directory, bool filterVariants = true)
    {
        _directory = System.IO.Path.GetFullPath(directory);
        _graphics = new GraphicsDeviceManager(this)
        {
            GraphicsProfile = GraphicsProfile.HiDef,
            PreferredBackBufferWidth = 1280,
            PreferredBackBufferHeight = 720,
            SynchronizeWithVerticalRetrace = false
        };
        IsFixedTimeStep = false;
        Window.Title = "Map rendering comparison";
        _cases.Add(("original", new MapRenderSettings { EnableEnhancements = false }));
        _cases.Add(("before", new MapRenderSettings { UseIndividualProfiles = false }));
        _cases.Add(("after", new MapRenderSettings()));
        if (!filterVariants) return;
        _cases.Add(("no-color", new MapRenderSettings { EnableColorCorrection = false }));
        foreach (float bias in new[] { 0f, -.5f, -.75f, -1f })
        {
            var settings = new MapRenderSettings();
            settings.Forest.MipLodBias = settings.Hills.MipLodBias = settings.Plains.MipLodBias =
                settings.Mountains.MipLodBias = settings.Route.MipLodBias = bias;
            _cases.Add(($"lod-{bias.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture)}", settings));
        }
        _cases.Add(("no-mipmaps", new MapRenderSettings { EnableMipmaps = false }));
        var linearRoute = new MapRenderSettings();
        linearRoute.Route.Filter = TextureFilter.Linear;
        _cases.Add(("route-linear", linearRoute));
    }

    protected override void LoadContent()
    {
        Directory.CreateDirectory(_directory);
        _map = new MapScreen(GraphicsDevice, Content);
        _map.Initialize();
        _map.LoadContent();
        var snapshot = new GameSnapshot { Status = GameStatus.Playing, Phase = TurnPhase.Actions, TurnNumber = 3 };
        foreach (var color in new[] { PlayerColor.Red, PlayerColor.Blue, PlayerColor.White, PlayerColor.Orange })
            snapshot.Players.Add(new PlayerSnapshot { Id = Guid.NewGuid(), Color = color, Name = "Проверка", VictoryPoints = 2 });
        snapshot.YouPlayerId = snapshot.Players[0].Id;
        snapshot.CurrentPlayerId = snapshot.Players[1].Id;
        _map.ApplySnapshot(snapshot, null);
        Microsoft.Xna.Framework.Input.Mouse.SetPosition(10, 450);
        File.WriteAllText(System.IO.Path.Combine(_directory, "measurements.txt"),
            $"Adapter: {GraphicsDevice.Adapter.Description}\nProfile: {GraphicsDevice.GraphicsProfile}\n" +
            "Times: median of 5 batches of 30 draws + synchronous GPU readback, not in-game FPS.\n");
        VerifyAlpha();
        var json = new System.Text.Json.JsonSerializerOptions { WriteIndented = true, IncludeFields = true };
        json.Converters.Add(new System.Text.Json.Serialization.JsonStringEnumConverter());
        File.WriteAllText(System.IO.Path.Combine(_directory, "profiles.json"),
            System.Text.Json.JsonSerializer.Serialize(_map.RenderSettings, json));
        // Verify RenderSettings is a deep snapshot, including mutable curve arrays.
        var copy = _map.RenderSettings;
        copy.Forest.ToneCurve[1] = Vector2.One;
        if (_map.RenderSettings.Forest.ToneCurve[1] == Vector2.One)
            throw new InvalidOperationException("Render profile clone leaked mutable curve data.");
    }

    private void SetDisplayMode(bool fullscreen)
    {
        var mode = GraphicsAdapter.DefaultAdapter.CurrentDisplayMode;
        _graphics.IsFullScreen = fullscreen;
        _graphics.HardwareModeSwitch = false;
        _graphics.PreferredBackBufferWidth = fullscreen ? mode.Width : 1280;
        _graphics.PreferredBackBufferHeight = fullscreen ? mode.Height : 720;
        _graphics.ApplyChanges();
    }

    private void VerifyDisplayMode()
    {
        SdlInput.SyncDrawableResolution(Window, GraphicsDevice);
        SdlInput.GetDrawableSize(Window.Handle, out int width, out int height);
        var p = GraphicsDevice.PresentationParameters;
        File.AppendAllText(System.IO.Path.Combine(_directory, "measurements.txt"),
            $"{(_graphics.IsFullScreen ? "Fullscreen" : "Windowed")}: client {Window.ClientBounds.Width}x{Window.ClientBounds.Height}, " +
            $"drawable {width}x{height}, backbuffer {p.BackBufferWidth}x{p.BackBufferHeight}\n");
        if (width != p.BackBufferWidth || height != p.BackBufferHeight)
            throw new InvalidOperationException("Display mode backbuffer/drawable mismatch.");
    }

    private void VerifyAlpha()
    {
        foreach (string key in new[] { "Forest", "Hills", "Plains", "Mountains", "Route" })
            VerifyTextureAlpha(key);
    }

    private void VerifyTextureAlpha(string key)
    {
        string path = System.IO.Path.Combine(AppContext.BaseDirectory, "assets", "tiles", key + ".png");
        using var original = MapTextureProcessor.Load(GraphicsDevice, path,
            new MapRenderSettings { EnableEnhancements = false }, key == "Route");
        using var enhanced = MapTextureProcessor.Load(GraphicsDevice, path, new MapRenderSettings(), key == "Route");
        int width = original.Width, height = original.Height;
        for (int level = 0; level < original.LevelCount; level++)
        {
            var a = new Color[width * height];
            var b = new Color[a.Length];
            original.GetData(level, null, a, 0, a.Length);
            enhanced.GetData(level, null, b, 0, b.Length);
            for (int i = 0; i < a.Length; i++)
                if (a[i].A != b[i].A || b[i].R > b[i].A || b[i].G > b[i].A || b[i].B > b[i].A)
                    throw new InvalidOperationException($"Invalid premultiplied alpha at mip {level}, pixel {i}.");
            width = Math.Max(1, width / 2);
            height = Math.Max(1, height / 2);
        }
        File.AppendAllText(System.IO.Path.Combine(_directory, "measurements.txt"),
            $"PASS: {key} alpha unchanged, RGB <= alpha at every pixel of {original.LevelCount} mip levels.\n");
    }

    protected override void Draw(GameTime gameTime)
    {
        // SDL applies display mode transitions asynchronously; inspect on the
        // following frame, after its event queue has been pumped.
        if (_displayModeStep < 3)
        {
            VerifyDisplayMode();
            if (_displayModeStep == 0) SetDisplayMode(true);
            if (_displayModeStep == 1) SetDisplayMode(false);
            _displayModeStep++;
            return;
        }
        if (_case >= _cases.Count) { Exit(); return; }
        var (name, settings) = _cases[_case++];
        var load = Stopwatch.StartNew();
        _map.ApplyRenderSettings(settings);
        load.Stop();
        foreach (var size in new[] { new Point(1920, 1080), new Point(1280, 720), new Point(2200, 1238) })
        {
            // Test-only target at EXACT capture resolution, never resampled.
            using var target = new RenderTarget2D(GraphicsDevice, size.X, size.Y, false,
                SurfaceFormat.Color, DepthFormat.None);
            GraphicsDevice.SetRenderTarget(target);
            var pixels = new Color[size.X * size.Y];
            for (int i = 0; i < 30; i++) _map.Draw(gameTime);
            GraphicsDevice.SetRenderTarget(null);
            target.GetData(pixels);
            if (name == "before") _beforePixels[size] = pixels.ToArray();
            var times = new List<double>();
            for (int batch = 0; batch < 5; batch++)
            {
                GraphicsDevice.SetRenderTarget(target);
                var timer = Stopwatch.StartNew();
                for (int i = 0; i < 30; i++) _map.Draw(gameTime);
                GraphicsDevice.SetRenderTarget(null);
                target.GetData(pixels);
                timer.Stop();
                times.Add(timer.Elapsed.TotalMilliseconds);
            }
            times.Sort();
            using var file = File.Create(System.IO.Path.Combine(_directory, $"{name}-{size.X}x{size.Y}.png"));
            target.SaveAsPng(file, size.X, size.Y);
            if (name == "after")
            {
                GraphicsDevice.SetRenderTarget(target);
                VerifyUnchangedHudAndTokens(pixels, size);
                GraphicsDevice.SetRenderTarget(null);
            }
            File.AppendAllText(System.IO.Path.Combine(_directory, "measurements.txt"),
                $"{name} {size.X}x{size.Y}: load {load.Elapsed.TotalMilliseconds:F1} ms; " +
                $"30 draws + readback median {times[2]:F1} ms\n");
        }
    }

    private void VerifyUnchangedHudAndTokens(Color[] after, Point size)
    {
        var before = _beforePixels[size];
        float scale = Math.Min(size.X / 1920f, size.Y / 1080f);
        var offset = new Vector2((size.X-1920*scale)/2, (size.Y-1080*scale)/2);
        // Whole top HUD, sidebar, and resource dock must be byte-identical.
        foreach (var rect in new[] { new Rectangle(0,0,1920,115), new Rectangle(1470,120,426,936), new Rectangle(28,958,740,104) })
            for (int y = (int)(rect.Top*scale+offset.Y); y < (int)(rect.Bottom*scale+offset.Y); y++)
            for (int x = (int)(rect.Left*scale+offset.X); x < (int)(rect.Right*scale+offset.X); x++)
                if (before[y*size.X+x] != after[y*size.X+x])
                    throw new InvalidOperationException($"Terrain correction leaked into HUD at {x},{y}.");
        var flags = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
        var board = (BoardState)typeof(MapScreen).GetField("_board", flags)!.GetValue(_map)!;
        var world = (Matrix)typeof(MapScreen).GetProperty("BoardToHud", flags)!.GetValue(_map)! *
                    (Matrix)typeof(MapScreen).GetProperty("HudToScreen", flags)!.GetValue(_map)!;
        foreach (var hex in board.Hexes.Values)
        {
            var p = Vector2.Transform(HexLayout.ToWorld(hex.Coords), world).ToPoint();
            for (int dy = -2; dy <= 2; dy++)
            for (int dx = -2; dx <= 2; dx++)
                if (before[(p.Y+dy)*size.X+p.X+dx] != after[(p.Y+dy)*size.X+p.X+dx])
                    throw new InvalidOperationException($"Terrain correction leaked into number {hex.NumberToken} at {p}, offset {dx},{dy}: " +
                        $"{before[(p.Y+dy)*size.X+p.X+dx]} -> {after[(p.Y+dy)*size.X+p.X+dx]}.");
        }
        File.AppendAllText(System.IO.Path.Combine(_directory, "measurements.txt"),
            $"PASS: HUD, player highlight and all number token centres byte-identical at {size.X}x{size.Y}.\n");
    }

    protected override void UnloadContent() => _map?.UnloadContent();
}
