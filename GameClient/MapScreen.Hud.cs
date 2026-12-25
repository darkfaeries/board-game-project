using FontStashSharp;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Input;

namespace GameClient;

public partial class MapScreen
{
    // Coordinates are in the same 1920 × 1080 space as the Penpot board.
    private static readonly Rectangle DesignArea = new(0, 0, 1920, 1080);
    private static readonly Rectangle MapArea = new(111, 148, 1262, 767);
    private static readonly Rectangle Sidebar = new(1470, 120, 426, 936);
    private static readonly Rectangle MenuButton = new(1748, 30, 145, 64);
    private static readonly Rectangle ExploreButton = new(1503, 610, 360, 84);
    private static readonly Rectangle CampButton = new(1503, 708, 360, 84);
    private static readonly Rectangle TradeButton = new(1503, 806, 360, 84);
    private static readonly Rectangle EndTurnButton = new(1503, 940, 360, 84);
    private static readonly Color Ivory = new(245, 228, 191);
    private static readonly (ResourceType Type, string Icon)[] Resources =
    {
        (ResourceType.Meat, "meat"), (ResourceType.Bone, "bone"),
        (ResourceType.Flint, "flint"), (ResourceType.Hides, "hide")
    };
    private static readonly string[] ProgressIcons = { "meat", "spear", "camp", "hide" };
    private static readonly string ArtDirectory = System.IO.Path.Combine(AppContext.BaseDirectory, "assets", "painted");
    private readonly Dictionary<string, Texture2D> _art = new();
    private bool _exploreOpen;
    private bool _tradeOpen;

    private Matrix HudToScreen
    {
        get
        {
            var viewport = _graphicsDevice.Viewport;
            float scale = Math.Min(viewport.Width / 1920f, viewport.Height / 1080f);
            return Matrix.CreateScale(scale, scale, 1) * Matrix.CreateTranslation(
                (viewport.Width - 1920 * scale) / 2, (viewport.Height - 1080 * scale) / 2, 0);
        }
    }

    private float _zoom = 1f;
    private Vector2 _pan;
    private Point? _dragPoint;
    private int? _lastWheel;
    private readonly RasterizerState _mapClip = new() { CullMode = CullMode.None, ScissorTestEnable = true };

    private float BoardScale
    {
        get
        {
            var size = _boardMax - _boardMin;
            return _zoom * Math.Min(MapArea.Width / size.X, MapArea.Height / size.Y);
        }
    }

    private void UpdateCamera(Point cursor, MouseState mouse)
    {
        int wheel = mouse.ScrollWheelValue;
        int delta = wheel - (_lastWheel ?? wheel);
        _lastWheel = wheel;
        if (IsGameOver || HasIncomingTradeForMe || HasPendingDiscards || _tradeOpen || _exploreOpen)
        {
            _dragPoint = null;
            return;
        }

        if (mouse.LeftButton == ButtonState.Released)
        {
            _dragPoint = null;
            if (delta == 0 || !MapArea.Contains(cursor)) return;

            float previous = _zoom;
            _zoom = Math.Clamp(previous * MathF.Pow(1.15f, delta / 120f), 1f, 6f);
            // Keep the world position under the cursor fixed while scaling.
            var anchor = cursor.ToVector2() - MapArea.Center.ToVector2();
            _pan = anchor + (_pan - anchor) * (_zoom / previous);
        }
        else
        {
            if (_dragPoint == null && _pointerPressOrigin is Point start && MapArea.Contains(start)
                && Vector2.DistanceSquared(start.ToVector2(), cursor.ToVector2()) >= 36)
            {
                _dragPoint = start;
                _pointerPressOrigin = null; // Dragging must not place a camp on release.
            }
            if (_dragPoint is not Point last) return;
            _pan += (cursor - last).ToVector2();
            _dragPoint = cursor;
        }

        var overflow = (_boardMax - _boardMin) * BoardScale - MapArea.Size.ToVector2();
        var limit = Vector2.Max(Vector2.Zero, overflow / 2);
        _pan = Vector2.Clamp(_pan, -limit, limit);
    }

    private Matrix BoardToHud
    {
        get
        {
            float scale = BoardScale;
            var offset = MapArea.Center.ToVector2() + _pan - (_boardMax + _boardMin) * (scale / 2);
            return Matrix.CreateScale(scale, scale, 1) * Matrix.CreateTranslation(offset.X, offset.Y, 0);
        }
    }

    private Point ToHud(Point point) => Vector2.Transform(point.ToVector2(), Matrix.Invert(HudToScreen)).ToPoint();
    private Point HudMouse => ToHud(WindowPointer.InViewport(_graphicsDevice));
    private Point InteractiveHudMouse => _tutorialActive ? new Point(-1, -1) : HudMouse;
    private static Rectangle ExplorerOption(int index) => new(1180, 615 + index * 70, 280, 64);

    private void LoadPaintedArt()
    {
        _art.Add("barter-panel", Texture2D.FromFile(_graphicsDevice, System.IO.Path.Combine(ArtDirectory, "barter-panel.jpg")));
        foreach (string path in Directory.EnumerateFiles(ArtDirectory, "*.png"))
        {
            string key = System.IO.Path.GetFileNameWithoutExtension(path);
            if (Enum.TryParse<TerrainType>(key, true, out _)) continue; // Loaded with mipmaps for the board.
            _art.Add(key, Texture2D.FromFile(_graphicsDevice, path, DefaultColorProcessors.PremultiplyAlpha));
        }
    }

    private void Art(string key, Rectangle bounds, Color? tint = null) =>
        _spriteBatch.Draw(_art[key], bounds, tint ?? Color.White);

    private void DrawPanelFrame(Rectangle bounds)
    {
        var texture = _art["action-dialog-frame"];
        const int sourceBorder = 92;
        const int border = 40;
        for (int row = 0; row < 3; row++)
        for (int col = 0; col < 3; col++)
        {
            int sourceX = col == 2 ? texture.Width - sourceBorder : col * sourceBorder;
            int sourceY = row == 2 ? texture.Height - sourceBorder : row * sourceBorder;
            var source = new Rectangle(sourceX, sourceY,
                col == 1 ? texture.Width - 2 * sourceBorder : sourceBorder,
                row == 1 ? texture.Height - 2 * sourceBorder : sourceBorder);
            int x = col == 2 ? bounds.Right - border : bounds.X + col * border;
            int y = row == 2 ? bounds.Bottom - border : bounds.Y + row * border;
            var destination = new Rectangle(x, y,
                col == 1 ? bounds.Width - 2 * border : border,
                row == 1 ? bounds.Height - 2 * border : border);
            _spriteBatch.Draw(texture, destination, source, Color.White);
        }
    }

    private void Label(string text, Rectangle box, int fontSize, Color? color = null)
    {
        if (string.IsNullOrEmpty(text)) return;
        var font = _numberFontSystem.GetFont(fontSize * 1.18f);
        var size = font.MeasureString(text);
        float scale = Math.Min(1, Math.Min(box.Width / size.X, box.Height / size.Y));
        var pos = new Vector2(box.X,
            box.Y + (box.Height - size.Y * scale) / 2);
        _spriteBatch.DrawString(font, text, pos, color ?? Ivory, scale: new Vector2(scale));
    }

    private void CenteredLabel(string text, Rectangle box, int size, Color? color = null, bool wrap = false)
    {
        if (string.IsNullOrWhiteSpace(text)) return;
        var font = _numberFontSystem.GetFont(size * 1.18f);
        var ink = font.TextBounds(text, Vector2.Zero);
        float width = ink.X2 - ink.X;
        string? secondLine = null;
        Bounds secondInk = default;
        if (wrap && width > box.Width)
        {
            // Split near the middle at a word boundary. Keep unbroken names on one line.
            int middle = text.Length / 2;
            int left = text.LastIndexOf(' ', middle);
            int right = text.IndexOf(' ', middle);
            int split = left < 0 || (right >= 0 && right - middle < middle - left) ? right : left;
            if (split > 0 && split < text.Length - 1)
            {
                secondLine = text[(split + 1)..].TrimStart();
                text = text[..split].TrimEnd();
                ink = font.TextBounds(text, Vector2.Zero);
                secondInk = font.TextBounds(secondLine, new Vector2(0, font.LineHeight));
                width = Math.Max(ink.X2 - ink.X, secondInk.X2 - secondInk.X);
            }
        }

        float bottom = secondLine == null ? ink.Y2 : secondInk.Y2;
        float scale = Math.Min(1f, Math.Min(box.Width / Math.Max(1, width), box.Height / Math.Max(1, bottom - ink.Y)));
        var center = box.Location.ToVector2() + box.Size.ToVector2() * .5f;
        float y = center.Y - (ink.Y + bottom) * .5f * scale;
        void DrawLine(string line, Bounds bounds, float top)
        {
            var pos = new Vector2(center.X - (bounds.X + bounds.X2) * .5f * scale, top);
            _spriteBatch.DrawString(font, line, pos, color ?? Ivory, scale: new Vector2(scale));
        }
        DrawLine(text, ink, y);
        if (secondLine != null) DrawLine(secondLine, secondInk, y + font.LineHeight * scale);
    }

    private void DrawPaintedButton(Rectangle button, string title, bool enabled, bool highlight,
        string? icon = null, bool amber = false, int fontSize = 24)
    {
        var tint = enabled ? Color.White : new Color(152, 148, 142);
        if (!_tutorialActive && enabled && highlight && Mouse.GetState().LeftButton == ButtonState.Pressed) tint = Color.LightGray;
        Art(amber ? "button-amber" : "button-slate", button, tint);
        if (enabled && highlight) _spriteBatch.Draw(_pixel, button, new Color(255, 194, 99) * 0.12f);
        var box = button;
        box.Inflate(-Math.Max(3, button.Width / 12), -Math.Max(2, button.Height / 8));
        if (icon != null)
        {
            Art(icon, new Rectangle(button.X + 42, button.Y + 17, 50, 50), tint);
            box.X = button.X + 105;
            box.Width = button.Width - 130;
        }
        CenteredLabel(title, box, fontSize, amber ? new Color(52, 32, 15) : enabled ? Ivory : Color.Silver);
    }

    private static (string Portrait, string Tribe) Identity(PlayerColor color) => color switch
    {
        PlayerColor.Blue => ("portrait-blue", "Синее"),
        PlayerColor.White => ("portrait-green", "Зелёное"),
        PlayerColor.Orange => ("portrait-yellow", "Жёлтое"),
        _ => ("portrait-red", "Красное"),
    };

    private static string Score(int? points) => points switch
    {
        null => "—",
        1 => "1 очко",
        2 or 3 or 4 => $"{points} очка",
        _ => $"{points} очков",
    };

    private void DrawHud()
    {
        if (_snapshot is not { } game) return;
        _spriteBatch.Begin(transformMatrix: HudToScreen, samplerState: SamplerState.LinearClamp);
        var mouse = InteractiveHudMouse;
        Art("dock", new Rectangle(22, 18, 450, 88));
        string turn = game.IsMyTurn ? "Ваш ход" : game.CurrentPlayer?.DisplayName ?? "Ожидание";
        Label(turn, new Rectangle(76, 31, 216, 52), 40);
        Label(game.TurnNumber is int n ? $"Ход {n}" : PhaseName(game.Phase), new Rectangle(306, 39, 125, 43), 30);
        PlayerSnapshot? hoveredPlayer = null;
        int hoveredCardCenter = 0;
        float activePlayerIntensity = ActivePlayerIntensity;
        for (int i = 0; i < game.Players.Count; i++)
        {
            var player = game.Players[i];
            int x = 500 + i * 290;
            var card = new Rectangle(x, 12, 280, 96);
            var portraitBounds = new Rectangle(x + 10, 19, 80, 80);
            bool isCurrentPlayer = player.Id == _snapshot.CurrentPlayerId;
            bool highlight = isCurrentPlayer && !IsGameOver &&
                             game.Status is GameStatus.Setup or GameStatus.Playing;
            if (highlight) DrawActivePlayerOuterGlow(card, activePlayerIntensity);
            Art("dock", card);
            var (portrait, tribe) = Identity(player.Color);
            if (highlight) DrawActivePlayerHighlight(card, portraitBounds, portrait, activePlayerIntensity);
            Art(portrait, portraitBounds);
            CenteredLabel($"{tribe} племя", new Rectangle(x + 96, 38, 144, 24), 19,
                highlight ? Color.Lerp(Ivory, ActivePlayerText, activePlayerIntensity) : null);
            CenteredLabel(Score(player.VictoryPoints), new Rectangle(x + 96, 64, 144, 22), 18,
                new Color(238, 198, 122));
            if (card.Contains(mouse) || (_tutorialActive && TutorialPlayerDetailsIndex == i))
            {
                hoveredPlayer = player;
                hoveredCardCenter = card.Center.X;
            }
        }
        DrawPaintedButton(MenuButton, "Меню", true, MenuButton.Contains(mouse));
        DrawPanelFrame(Sidebar);
        CenteredLabel("Ваше племя", new Rectangle(1510, 151, 346, 48), 38);
        if (game.You is { } me) DrawTribe(me, mouse);
        DrawPaintedButton(ExploreButton, HasMoveRoute ? $"Переместить ({_selectedRoute.Count - 1})" : "Исследовать",
            CanBuild && (!HasMoveRoute || CanConfirmMove), _exploreOpen || ExploreButton.Contains(mouse), "explore", fontSize: 32);
        DrawPaintedButton(CampButton, "Лагерь", CanBuild, _boardActionMode == BoardActionMode.ConvertToCamp || CampButton.Contains(mouse), "camp", fontSize: 32);
        DrawPaintedButton(TradeButton, "Обмен", CanTrade, _tradeOpen || TradeButton.Contains(mouse), "trade", fontSize: 32);
        bool rollPhase = game.Status == GameStatus.Playing && game.Phase == TurnPhase.Roll && !game.RollUsed;
        string turnLabel = game.Status == GameStatus.Setup
            ? game.Phase == TurnPhase.SetupRoll ? "Бросить кубики" : "Расстановка"
            : rollPhase ? "Бросить кубики" : EndTurnLabel;
        DrawPaintedButton(EndTurnButton, turnLabel,
            AvailableTurnAction is not null, EndTurnButton.Contains(mouse), amber: true, fontSize: 30);

        if (_exploreOpen && CanBuild)
        {
            DrawButton(ExplorerOption(0), "Создать исследователя", true, ExplorerOption(0).Contains(mouse));
            DrawButton(ExplorerOption(1), "Переместить", true, ExplorerOption(1).Contains(mouse));
        }
        if (game.Status == GameStatus.Setup) DrawSetupInstructions();
        else if (_message == null)
        {
            string status = $"Фаза: {PhaseName(game.Phase)}";
            if (game.LastRoll is int roll) status += $" · Выпало {roll}";
            else if (game.RollUsed) status += " · Кубики брошены";
            Label(status, new Rectangle(800, 975, 620, 44), 26);
        }
        if (new Rectangle(22, 18, 450, 88).Contains(mouse))
            CenteredLabel($"{game.You?.DisplayName} · Код игры {game.GameCode}", new Rectangle(28, 102, 450, 38), 23);
        if (hoveredPlayer != null) DrawPlayerDetails(hoveredPlayer, hoveredCardCenter);
        DrawProductionIcons();
        if (_tradeOpen && game.Phase == TurnPhase.Trade && game.IsMyTurn) DrawTradePanel();
        if (HasPendingDiscards)
        {
            if (HasPendingDiscard) DrawDiscardPanel();
            else DrawPendingWaitPanel();
        }
        if (HasIncomingTradeForMe) DrawIncomingTradePanel();
        DrawMessage();
        if (MyChoice is { } choice) DrawExplorationChoice(choice);
        if (IsGameOver) DrawVictoryOverlay();
        DrawResourceProductionTooltip();
        if (_tutorialActive) DrawTutorialOverlay();
        _spriteBatch.End();
    }

    private void DrawTribe(PlayerSnapshot me, Point mouse)
    {
        var (portrait, tribe) = Identity(me.Color);
        var identity = new Rectangle(1528, 214, 310, 104);
        const int portraitSize = 92;
        Art(portrait, new Rectangle(identity.X, identity.Center.Y - portraitSize / 2, portraitSize, portraitSize));
        int nameLeft = identity.X + portraitSize + 16;
        CenteredLabel($"{tribe} племя",
            new Rectangle(nameLeft, identity.Y, identity.Right - nameLeft, identity.Height), 32);
        _spriteBatch.Draw(_pixel, new Rectangle(1510, 344, 346, 2), new Color(149, 108, 71));
        Label("Развитие племени", new Rectangle(1510, 362, 346, 38), 30);
        for (int i = 0; i < ProgressTypes.Length; i++)
        {
            var row = ProgressRowBounds(i);
            var type = ProgressTypes[i];
            int level = me.ProgressLevel(type);
            var cost = ProgressCost(level + 1);
            bool canUpgrade = CanBuild && !HasPendingDiscards && !HasPendingTrade && cost.Length > 0 &&
                              HasResources(me, cost);
            if (row.Contains(mouse) || (_tutorialActive && TutorialProgressTipIndex == i))
            {
                _spriteBatch.Draw(_pixel, row, Color.Wheat * 0.12f);
                DrawProgressTip(row, type, level, cost, me);
            }
            Art(ProgressIcons[i], new Rectangle(row.X, row.Y + 4, 34, 34));
            Label(ProgressName(type), new Rectangle(row.X + 46, row.Y, 112, 42), 26);
            for (int j = 0; j < GameConstants.MaxProgressLevel; j++)
            {
                var cell = new Rectangle(row.X + 164 + 28 * j, row.Y + 12, 23, 22);
                _spriteBatch.Draw(_pixel, cell, new Color(143, 108, 71));
                cell.Inflate(-1, -1);
                _spriteBatch.Draw(_pixel, cell, j < level ? new Color(233, 163, 67) : new Color(39, 43, 43));
            }
            var upgradeButton = new Rectangle(row.Right - 39, row.Y + 3, 37, 37);
            DrawTradeControl("barter-plus", upgradeButton, "", 0, canUpgrade, mouse);
        }
        if (HasExplorationOptions) return;

        Art("dock", ResourcePanelBounds);
        for (int i = 0; i < Resources.Length; i++)
        {
            DrawResourceHudItem(me, i, Resources[i].Icon);
        }
    }

    private void DrawProgressTip(Rectangle row, ProgressType type, int level,
        (ResourceType Resource, int Amount)[] cost, PlayerSnapshot player)
    {
        const int width = 432;
        int height = cost.Length == 0 ? 106 : 128;
        var tip = new Rectangle(Sidebar.Left - width - 12, row.Center.Y - height / 2, width, height);
        EnsureTutorialTextures();
        DrawSoftBoxShadow(tip, spread: 24, offsetX: 0, offsetY: 10, Color.Black * 0.64f);
        DrawDialogFrameNineSlice(tip, border: 22);

        string title = cost.Length == 0 ? ProgressName(type) : $"{ProgressName(type)} · Уровень {level + 1}";
        CenteredLabel(title, new Rectangle(tip.X + 30, tip.Y + 15, width - 60, 38), 28);
        if (cost.Length == 0)
        {
            CenteredLabel("Максимальный уровень", new Rectangle(tip.X + 30, tip.Y + 58, width - 60, 36), 22);
            return;
        }

        const int cellWidth = 118;
        int x = tip.Center.X - cost.Length * cellWidth / 2;
        foreach (var (resource, amount) in cost)
        {
            bool enough = player.Resource(resource) >= amount;
            var icon = Resources.First(entry => entry.Type == resource).Icon;
            var color = enough ? Ivory : new Color(244, 157, 138);
            _spriteBatch.Draw(_pixel, new Rectangle(x + 4, tip.Y + 54, cellWidth - 8, 58), Color.Black * .26f);
            Art(icon, new Rectangle(x + 18, tip.Y + 58, 28, 28), enough ? Color.White : Color.Gray);
            CenteredLabel($"×{amount}", new Rectangle(x + 52, tip.Y + 56, 47, 32), 23, color);
            CenteredLabel(ResourceName(resource), new Rectangle(x + 7, tip.Y + 88, cellWidth - 14, 22), 21, color);
            x += cellWidth;
        }
    }

    private void DrawPlayerDetails(PlayerSnapshot player, int cardCenter)
    {
        const int width = 576;
        int x = Math.Clamp(cardCenter - width / 2, 20, DesignArea.Right - width - 20);
        var panel = new Rectangle(x, 115, width, 216);
        EnsureTutorialTextures();
        DrawSoftBoxShadow(panel, spread: 26, offsetX: 0, offsetY: 10, Color.Black * 0.65f);
        DrawDialogFrameNineSlice(panel, border: 24);

        Art(Identity(player.Color).Portrait, new Rectangle(panel.X + 41, panel.Y + 24, 50, 50));
        CenteredLabel(player.DisplayName, new Rectangle(panel.X + 108, panel.Y + 21, 411, 58), 29, wrap: true);
        _spriteBatch.Draw(_pixel, new Rectangle(panel.X + 39, panel.Y + 84, width - 78, 1), Color.Wheat * .50f);

        const int cellWidth = 124;
        for (int i = 0; i < Resources.Length; i++)
        {
            var (resource, icon) = Resources[i];
            int cellX = panel.X + 40 + i * cellWidth;
            var cell = new Rectangle(cellX + 3, panel.Y + 94, cellWidth - 6, 63);
            _spriteBatch.Draw(_pixel, cell, Color.Black * .28f);
            Art(icon, new Rectangle(cellX + 15, panel.Y + 100, 31, 31));
            CenteredLabel(player.Resource(resource).ToString(),
                new Rectangle(cellX + 52, panel.Y + 100, 57, 31), 27);
            CenteredLabel(ResourceName(resource), new Rectangle(cell.X, panel.Y + 130, cell.Width, 25), 19);
        }

        CenteredLabel($"Лагеря {player.Camps.Count} · Исследователи {player.Explorers.Count} · Племена {player.TribesCollected}",
            new Rectangle(panel.X + 36, panel.Y + 165, width - 72, 29), 22);
    }
}
