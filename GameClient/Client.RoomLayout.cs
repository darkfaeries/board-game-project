using FontStashSharp;
using GameDomain.Friendship;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Myra.Graphics2D;
using Myra.Graphics2D.Brushes;
using Myra.Graphics2D.TextureAtlases;
using Myra.Graphics2D.UI;

namespace GameClient;

public partial class Client
{
    private static readonly Color RoomInk = new(250, 231, 195);
    private static readonly Color RoomMuted = new(211, 191, 157);
    private static readonly Color RoomGold = new(231, 166, 78);
    private static readonly Color RoomSlate = new(36, 32, 29);
    private static readonly Color RoomLine = new(116, 95, 73);
    private static readonly (MapChoice Type, string Name, string Image)[] RoomMaps =
    {
        (MapChoice.Random, "Случайная", "map-random"),
        (MapChoice.Earth, "Земля", "map-earth"),
        (MapChoice.Standard, "Стандартная", "map-standard")
    };

    private readonly Dictionary<string, Texture2D> _roomArt = new();
    private Texture2D? _roomVignette;
    private FontSystem _roomFont = null!;
    private string _joinCodeDraft = "";
    private int _roomFilter;
    private const int RoomRowsPerPage = 4;

    private void LoadRoomArt()
    {
        string assets = System.IO.Path.Combine(AppContext.BaseDirectory, "assets");
        var textures = new (string Key, string File)[]
        {
            ("background", "painted/backdrop.png"), ("frame", "rooms/frame.png"),
            ("gold", "painted/button-amber.png"), ("slate", "painted/button-slate.png"),
            ("title", "text.png"), ("back", "rooms/back.png"),
            ("invite-icon", "rooms/invite-icon.png"),
            ("difficulty-track", "rooms/difficulty-track.png"), ("difficulty-stone", "rooms/difficulty-stone.png"),
            ("blue", "painted/portrait-blue.png"), ("green", "painted/portrait-green.png"),
            ("red", "painted/portrait-red.png"), ("yellow", "painted/portrait-yellow.png"),
            ("map-random", "rooms/map-random.png"), ("map-earth", "rooms/map-earth.png"),
            ("map-standard", "rooms/map-standard.png"),
            ("ach-spear", "painted/spear.png"), ("ach-camp", "painted/camp.png"),
            ("ach-explore", "painted/explore.png"), ("ach-hide", "painted/hide.png"),
            ("ach-meat", "painted/meat.png"), ("ach-flint", "painted/flint.png")
        };
        foreach (var (key, file) in textures)
            _roomArt.Add(key, Texture2D.FromFile(GraphicsDevice, System.IO.Path.Combine(assets, file),
                DefaultColorProcessors.PremultiplyAlpha));
        _roomFont = new FontSystem();
        _roomFont.AddFont(File.ReadAllBytes(System.IO.Path.Combine(assets, "painted/Alegreya-Bold.ttf")));
        _roomArt.Add("badge", MakeCircleTexture(64, new Color(200, 60, 45)));
        _roomVignette = CreateRoomVignetteTexture(256, 256);
    }

    private Texture2D CreateRoomVignetteTexture(int width, int height)
    {
        var tex = new Texture2D(GraphicsDevice, width, height);
        var pixels = new Color[width * height];
        float cx = width / 2f;
        float cy = height / 2f;
        for (int y = 0; y < height; y++)
        {
            for (int x = 0; x < width; x++)
            {
                float dx = (x + 0.5f - cx) / cx;
                float dy = (y + 0.5f - cy) / cy;
                float dist = MathF.Sqrt(dx * dx + dy * dy);
                float t = MathHelper.Clamp((dist - 0.52f) / 0.85f, 0f, 1f);
                float alpha = t * t * 0.58f;
                pixels[y * width + x] = new Color(0f, 0f, 0f, alpha);
            }
        }
        tex.SetData(pixels);
        return tex;
    }

    private void BuildRoomPage()
    {
        _roomDesktop.FocusedKeyboardWidget = null;
        _roomCodeInput = null;
        _accountLoginInput = _accountPasswordInput = null;
        var root = new Panel { Background = RoomTexture("background") };
        if (_roomVignette is not null)
            RoomPlace(root, new Image { Renderable = new TextureRegion(_roomVignette) }, RoomDesign);
        switch (_roomPage)
        {
            case RoomPage.Home: BuildRoomHome(root); break;
            case RoomPage.Games: BuildGameList(root); break;
            case RoomPage.Join: BuildJoinRoom(root); break;
            case RoomPage.Create: BuildRoomForm(root, create: true); break;
            case RoomPage.Lobby: BuildLobby(root); break;
            case RoomPage.Settings: BuildRoomForm(root, create: false); break;
            case RoomPage.Registration: BuildAccountForm(root, register: true); break;
            case RoomPage.AccountLogin: BuildAccountForm(root, register: false); break;
            case RoomPage.Friends: BuildFriendsList(root); break;
            case RoomPage.AddFriend: BuildAddFriend(root); break;
            case RoomPage.Requests: BuildFriendRequests(root); break;
            case RoomPage.Invites: BuildLobbyInvites(root); break;
            case RoomPage.Achievements: BuildAchievementsPage(root); break;
            case RoomPage.Leaderboard: BuildLeaderboardPage(root); break;
        }
        if (_roomPage != RoomPage.Home)
            RoomButton(root, new Rectangle(24, 20, 220, 78), "", RoomBack, !_roomBusy, art: "back");
        _roomDesktop.Root = root;
        if (!_roomBusy)
            _roomDesktop.FocusedKeyboardWidget = _roomCodeInput ??
                (_accountLoginDraft.Length == 0 ? _accountLoginInput : _accountPasswordInput);
    }

    private void RoomBadge(Panel root, Rectangle button, int count)
    {
        if (count <= 0) return;
        var badge = new Rectangle(button.Right - 30, button.Top - 16, 44, 44);
        RoomImage(root, "badge", badge);
        RoomText(root, count > 9 ? "9+" : count.ToString(), badge, 26, true, Color.White);
    }
    
    

    private void BuildRoomHome(Panel root)
    {
        int frameHeight = _networkClient.IsSignedInToAccount ? 830 : 740;
        var homeFrame = new Rectangle(396, 95, 880, frameHeight);
        RoomShadowImage(root, "frame", homeFrame, spread: 14, offsetY: 14, opacity: 0.42f);
        RoomShadowImage(root, "frame", homeFrame, spread: 4, offsetY: 6, opacity: 0.48f);
        RoomImage(root, "frame", homeFrame);
        RoomShadowImage(root, "title", new Rectangle(561, 142, 550, 210), spread: 0, offsetY: 6, opacity: 0.52f, offsetX: 4);
        RoomImage(root, "title", new Rectangle(561, 142, 550, 210));

        int x, w, y;  
        if (_isConnected)
        {
            if (_networkClient.RoomConnection == RoomConnectionState.Connected)
                RoomButton(root, new Rectangle(586, 379, 500, 94), _gameStarted ? "Продолжить игру" : "Вернуться в лобби",
                    () => { if (_gameStarted) ShowGame(); else OpenRoomPage(RoomPage.Lobby); }, !_roomBusy, true);
            else
                RoomConnectionButton(root, new Rectangle(586, 379, 500, 94));
            RoomButton(root, new Rectangle(586, 485, 500, 82), "Покинуть комнату", () => _ = LeaveRoomAsync(), !_roomBusy);
            x = 586; w = 500; y = 585;
        }
        else
        {
            DrawHomeAccount(root);
            RoomButton(root, new Rectangle(556, 380, 560, 80), "Список игр", OpenGameList, !_roomBusy, true);
            RoomButton(root, new Rectangle(556, 470, 560, 80), "Создать комнату", OpenCreate, !_roomBusy);
            RoomButton(root, new Rectangle(556, 560, 560, 80), "Войти по коду", OpenJoin, !_roomBusy);
            x = 556; w = 560; y = 650;
        }
        if (_networkClient.IsSignedInToAccount)
        {
            var invites = new Rectangle(x, y, w, 80);   // той же ширины, что кнопки выше
            RoomButton(root, invites, "Приглашения", () => OpenRoomPage(RoomPage.Invites), !_roomBusy);
            RoomBadge(root, invites, _lobbyInvites.Count);
            y += 90;
        }

        RoomButton(root, new Rectangle(481, y, 166, 76), "Обучение", OpenTutorial, !_roomBusy, size: 25);
        RoomButton(root, new Rectangle(657, y, 196, 76), "Достижения", OpenAchievements, !_roomBusy, size: 25);
        RoomButton(root, new Rectangle(863, y, 162, 76), "Лидеры", OpenLeaderboard, !_roomBusy, size: 25);
        RoomButton(root, new Rectangle(1035, y, 156, 76), "Выйти", Exit, !_roomBusy, size: 25);
        RoomNotice(root, new Rectangle(440, y + 82, 792, 40));
    }
    
    private void BuildGameList(Panel root, bool behindDialog = false)
    {
        RoomFrame(root, new Rectangle(220, 75, 1232, 806), "Список игр");
        string[] labels = { "Все", "Открытые", "Приватные" };
        for (int i = 0; i < labels.Length; i++)
        {
            int filter = i;
            RoomButton(root, new Rectangle(305 + i * 275, 189, 264, 63), labels[i], () =>
            {
                _roomFilter = filter;
                _roomListPage = 0;
                BuildRoomPage();
            }, !behindDialog && !_roomBusy, _roomFilter == i, size: 33);
        }
        RoomButton(root, new Rectangle(1144, 189, 217, 63), "Обновить", RefreshRoomList,
            !behindDialog && !_roomBusy && _roomsRequest is null, size: 30);

        RoomText(root, "Название комнаты", new Rectangle(322, 267, 413, 45), 29, false, RoomMuted);
        RoomText(root, "Доступ", new Rectangle(753, 267, 232, 45), 29, true, RoomMuted);
        RoomText(root, "Игроки", new Rectangle(994, 267, 137, 45), 29, true, RoomMuted);
        RoomRule(root, new Rectangle(305, 316, 1056, 2));

        bool showPrivateRooms = _roomFilter == 2;
        var rooms = showPrivateRooms ? Array.Empty<RoomListing>() : _listedRooms;
        for (int i = 0; i < RoomRowsPerPage && _roomListPage * RoomRowsPerPage + i < rooms.Count; i++)
        {
            var room = rooms[_roomListPage * RoomRowsPerPage + i];
            int y = 321 + i * 81;
            RoomText(root, room.DisplayName, new Rectangle(322, y, 415, 73), 36, false);
            RoomText(root, "Открытая", new Rectangle(753, y, 232, 73), 31);
            RoomText(root, $"{room.Players}/{GameConstants.MaxPlayers}", new Rectangle(994, y, 137, 73), 32);
            RoomButton(root, new Rectangle(1144, y + 6, 217, 62),
                room.Players >= GameConstants.MaxPlayers ? "Заполнена" : "Войти",
                () => _ = EnterRoomAsync(room.Code, create: false),
                !behindDialog && !_roomBusy && room.Players < GameConstants.MaxPlayers, true, size: 31);
            RoomRule(root, new Rectangle(305, y + 78, 1056, 1));
        }
        if (rooms.Count == 0)
            RoomText(root, showPrivateRooms ? "Приватные комнаты пока недоступны" :
                _roomsRequest is not null ? "Загружаем комнаты…" : "Нет открытых комнат",
                new Rectangle(305, 385, 1056, 90), 39, true, RoomMuted);

        int pages = Math.Max(1, (rooms.Count + RoomRowsPerPage - 1) / RoomRowsPerPage);
        if (pages > 1)
        {
            RoomButton(root, new Rectangle(600, 661, 125, 53), "‹", () => ChangeRoomListPage(-1),
                !behindDialog && !_roomBusy && _roomListPage > 0, size: 34);
            RoomText(root, $"{_roomListPage + 1} / {pages}", new Rectangle(747, 661, 177, 53), 27);
            RoomButton(root, new Rectangle(946, 661, 125, 53), "›", () => ChangeRoomListPage(1),
                !behindDialog && !_roomBusy && _roomListPage + 1 < pages, size: 34);
        }
        if (!behindDialog) RoomNotice(root, new Rectangle(305, 714, 1056, 38));
        RoomButton(root, new Rectangle(351, 756, 440, 80), "Войти по коду", OpenJoin, !behindDialog && !_roomBusy);
        RoomButton(root, new Rectangle(838, 756, 484, 80), "Создать комнату", OpenCreate, !behindDialog && !_roomBusy, true);
    }

    private void ChangeRoomListPage(int delta)
    {
        _roomListPage += delta;
        BuildRoomPage();
    }

    private void BuildJoinRoom(Panel root)
    {
        if (_joinReturnPage == RoomPage.Games) BuildGameList(root, behindDialog: true);
        RoomPlace(root, new Panel { Background = new SolidBrush(new Color(0, 0, 0, 152)) }, RoomDesign);
        RoomFrame(root, new Rectangle(414, 160, 844, 633), "Вход в комнату");
        RoomText(root, "Код комнаты", new Rectangle(510, 285, 652, 47), 35, false);
        var code = RoomInput(root, new SessionCodeInput(), new Rectangle(510, 336, 652, 69),
            _joinCodeDraft, "", !_roomBusy, centerText: true);
        _roomCodeInput = code;
        code.TextChanged += (_, e) => _joinCodeDraft = e.NewValue;

        RoomText(root, "Пароль", new Rectangle(510, 432, 652, 42), 34, false, RoomMuted);
        RoomInput(root, new TextBox { PasswordField = true }, new Rectangle(510, 478, 652, 69),
            "", "", false, centerText: true);
        RoomNotice(root, new Rectangle(489, 569, 692, 56), "Вход по паролю пока недоступен.");
        RoomButton(root, new Rectangle(497, 669, 316, 79), "Отмена", RoomBack, !_roomBusy);
        RoomButton(root, new Rectangle(849, 669, 326, 79), "Войти",
            () => JoinFromCode(code.Text), !_roomBusy, true);
    }

    private void BuildLobby(Panel root)
    {
        RoomFrame(root, new Rectangle(169, 77, 1334, 794), "Лобби");
        RoomText(root, RoomDisplayName, new Rectangle(238, 195, 380, 65), 43, false);
        RoomText(root, "Открытая комната", new Rectangle(622, 197, 244, 55), 30, true, RoomMuted);
        var invite = RoomButton(root, new Rectangle(871, 190, 314, 66), "", OpenFriends,
            !_roomBusy && _networkClient.RoomConnection == RoomConnectionState.Connected);
        var caption = new HorizontalStackPanel
        {
            Spacing = 7,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center
        };
        caption.Widgets.Add(new Image
        {
            Renderable = RoomTexture("invite-icon"),
            Width = 46,
            Height = 35,
            VerticalAlignment = VerticalAlignment.Center
        });
        var inviteLabel = MakeRoomLabel("Пригласить", 32, false, RoomInk);
        inviteLabel.Wrap = false;
        inviteLabel.VerticalAlignment = VerticalAlignment.Center;
        caption.Widgets.Add(inviteLabel);
        invite.Content = caption;
        RoomButton(root, new Rectangle(1192, 190, 238, 66), $"Код: {_networkClient.GameCode}", CopyRoomCode,
            !_roomBusy, size: 31);
        RoomRule(root, new Rectangle(238, 269, 1191, 2));
        for (int i = 0; i < GameConstants.MaxPlayers; i++)
        {
            int x = 238 + i % 2 * 608;
            int y = 286 + i / 2 * 188;
            RoomPlace(root, RoomCard(), new Rectangle(x, y, 583, 174));
            if (i >= _roomPlayers.Count)
            {
                RoomText(root, i < _networkClient.PlayerCount ? "Подключённый игрок" : "Свободное место",
                    new Rectangle(x + 24, y + 31, 535, 107), 36, true, RoomMuted);
                continue;
            }

            var player = _roomPlayers[i];
            string portrait = player.Color.ToString() switch
            {
                "Blue" => "blue", "White" => "green", "Orange" => "yellow", _ => "red"
            };
            bool local = player.Name == _networkClient.AuthenticatedUsername;
            RoomImage(root, portrait, new Rectangle(x + 15, y + 13, 144, 144));
            RoomText(root, player.DisplayName, new Rectangle(x + 180, y + 28, 380, 65), 40, false);
            RoomText(root, local ? (_ownsRoom ? "Хозяин · Вы" : "Вы") : "В комнате",
                new Rectangle(x + 180, y + 100, 367, 44), 30, false, local ? RoomGold : RoomMuted);
        }

        string hint = _ownsRoom && _networkClient.PlayerCount < GameConstants.MinPlayers
            ? $"Для старта нужно минимум {GameConstants.MinPlayers} игрока." : "";
        bool showDifficulty = _ownsRoom && _networkClient.RoomConnection == RoomConnectionState.Connected;
        if (showDifficulty && _roomMessage.Length == 0)
        {
            RoomText(root, "Сложность бота", new Rectangle(613, 648, 386, 32), 25, true, RoomMuted);
            if (hint.Length > 0)
                RoomText(root, hint, new Rectangle(238, 650, 294, 77), 24, true, RoomMuted);
        }
        else
            RoomNotice(root, new Rectangle(254, 648, 1167, showDifficulty ? 36 : 52), hint);
        if (_networkClient.RoomConnection != RoomConnectionState.Connected)
        {
            RoomConnectionButton(root, new Rectangle(613, 731, 446, 89));
        }
        else if (_ownsRoom)
        {
            RoomButton(root, new Rectangle(236, 731, 360, 89), "Настройки", OpenSettings, !_roomBusy);
            bool canAddBot = !_roomBusy && _networkClient.PlayerCount < GameConstants.MaxPlayers;
            RoomDifficultySlider(root, canAddBot);
            RoomButton(root, new Rectangle(613, 738, 386, 82), "Добавить бота",
                () => _ = AddRoomBotAsync(_useModelBot), canAddBot, size: 35);
            RoomButton(root, new Rectangle(1016, 729, 414, 92), "Начать игру", () => _ = StartRoomGameAsync(),
                !_roomBusy && _networkClient.PlayerCount >= GameConstants.MinPlayers, true);
        }
        else
        {
            RoomText(root, "Ожидаем, когда хозяин начнёт игру", new Rectangle(254, 734, 1167, 76), 39, true, RoomMuted);
        }
    }

    private void RoomDifficultySlider(Panel root, bool enabled)
    {
        RoomText(root, "Обычная", new Rectangle(540, 682, 134, 46), 25, true, RoomMuted);
        RoomText(root, "Высокая", new Rectangle(959, 682, 136, 46), 25, false, RoomMuted);

        var slider = new HorizontalSlider(styleName: null)
        {
            Background = RoomTexture("difficulty-track"),
            Maximum = 1,
            Value = _useModelBot ? 1 : 0,
            Enabled = enabled,
            Opacity = enabled ? 1f : .52f
        };
        var stone = slider.ImageButton;
        stone.Content = null;
        stone.Width = 64;
        stone.Height = 52;
        stone.Background = stone.OverBackground = stone.PressedBackground =
            stone.DisabledBackground = RoomTexture("difficulty-stone");
        slider.ValueChangedByUser += (_, e) =>
        {
            _useModelBot = e.NewValue >= .5f;
            slider.Value = _useModelBot ? 1 : 0;
        };
        RoomPlace(root, slider, new Rectangle(672, 679, 268, 52));
    }

    private void RoomConnectionButton(Panel root, Rectangle bounds)
    {
        bool retry = _networkClient.RoomConnection == RoomConnectionState.ReconnectRequired;
        RoomButton(root, bounds, retry ? "Переподключиться" : "Переподключаемся…",
            () => _ = RetryRoomConnectionAsync(), retry && !_roomBusy, true);
    }

    private void BuildRoomForm(Panel root, bool create)
    {
        RoomFrame(root, new Rectangle(264, 54, 1144, 842), create ? "Создать комнату" : "Настройки комнаты");
        RoomText(root, "Название комнаты", new Rectangle(343, 153, 980, 48), 35, false);
        var name = RoomInput(root, new TextBox(), new Rectangle(343, 203, 986, 64),
            _roomNameDraft, "Название комнаты", !_roomBusy);
        name.TextChanged += (_, e) => _roomNameDraft = e.NewValue;
        if (create)
        {
            RoomText(root, "Тип карты", new Rectangle(343, 281, 330, 43), 35, false);
            for (int i = 0; i < RoomMaps.Length; i++)
            {
                var (type, title, preview) = RoomMaps[i];
                int x = 343 + i * 331;
                bool selected = _mapDraft == type;
                var card = RoomCard(selected);
                RoomImage(card, preview, new Rectangle(9, 8, 297, 173));
                RoomText(card, title, new Rectangle(9, 181, 297, 42), 34);
                RoomChoice(root, card, new Rectangle(x, 330, 315, 230), () =>
                {
                    _mapDraft = type;
                    BuildRoomPage();
                });
            }

            if (_mapDraft == MapChoice.Random)
            {
                RoomText(root, "Seed", new Rectangle(343, 582, 90, 48), 31, false);
                var seed = RoomInput(root, new TextBox(), new Rectangle(443, 582, 886, 48),
                    _mapSeedDraft, "Пусто — случайный seed", !_roomBusy);
                seed.TextChanged += (_, e) => _mapSeedDraft = e.NewValue;
            }
        }

        RoomNotice(root, new Rectangle(343, 707, 986, 43));
        RoomButton(root, new Rectangle(340, 784, 433, 77), "Отмена", RoomBack, !_roomBusy);
        RoomButton(root, new Rectangle(871, 784, 461, 77), create ? "Создать комнату" : "Сохранить",
            () =>
            {
                if (create) _ = EnterRoomAsync(null, create: true);
                else _ = SaveRoomNameAsync();
            }, !_roomBusy, true);
    }

    private void RoomChoice(Panel root, Panel card, Rectangle bounds, Action action)
    {
        var button = new Button { Content = card, Enabled = !_roomBusy, Padding = new Thickness(0) };
        button.Click += (_, _) => _menuUpdates.Enqueue(action);
        RoomPlace(root, button, bounds);
    }

    private void RoomFrame(Panel root, Rectangle bounds, string title)
    {
        RoomShadowImage(root, "frame", bounds, spread: 14, offsetY: 14, opacity: 0.40f);
        RoomShadowImage(root, "frame", bounds, spread: 4, offsetY: 6, opacity: 0.46f);
        RoomImage(root, "frame", bounds);
        var titleBox = new Rectangle(bounds.X + 63, bounds.Y + 32, bounds.Width - 126, 87);
        RoomText(root, title, new Rectangle(titleBox.X + 2, titleBox.Y + 4, titleBox.Width, titleBox.Height), 65, true, Color.Black * 0.65f);
        RoomText(root, title, titleBox, 65);
    }

    private void RoomShadowImage(Panel root, string key, Rectangle bounds, int spread, int offsetY, float opacity, int offsetX = 0)
    {
        var shadowBounds = new Rectangle(
            bounds.X - spread + offsetX,
            bounds.Y - spread + offsetY,
            bounds.Width + 2 * spread,
            bounds.Height + 2 * spread);
        RoomPlace(root, new Image { Renderable = RoomTexture(key), Color = Color.Black * opacity }, shadowBounds);
    }

    private void RoomNotice(Panel root, Rectangle bounds, string hint = "")
    {
        string message = _roomMessage.Length > 0 ? _roomMessage : hint;
        if (message.Length > 0)
            RoomText(root, message, bounds, 29, true, _roomMessageError ? new Color(255, 164, 135) : RoomMuted);
    }

    private TextureRegion RoomTexture(string key) => new(_roomArt[key]);

    private void RoomImage(Panel root, string key, Rectangle bounds) =>
        RoomPlace(root, new Image { Renderable = RoomTexture(key) }, bounds);

    private int S(int value) => Math.Max(1, (int)MathF.Round(value * _roomScale));
    private int SCoord(int value) => (int)MathF.Round(value * _roomScale);

    private void RoomRule(Panel root, Rectangle bounds) =>
        RoomPlace(root, new Panel { Background = new SolidBrush(RoomGold * .65f) }, bounds);

    private Panel RoomCard(bool selected = false) => new()
    {
        Background = new SolidBrush(RoomSlate),
        Border = new SolidBrush(selected ? RoomGold : RoomLine),
        BorderThickness = new Thickness(S(selected ? 3 : 2))
    };

    private Label MakeRoomLabel(string text, int size, bool center, Color? color) => new()
    {
        Text = text,
        Font = _roomFont.GetFont(Math.Max(10f, size * _roomScale)),
        TextColor = color ?? RoomInk,
        TextAlign = center ? FontStashSharp.RichText.TextHorizontalAlignment.Center :
            FontStashSharp.RichText.TextHorizontalAlignment.Left,
        Wrap = true
    };

    private void RoomText(Panel root, string text, Rectangle bounds, int size, bool center = true, Color? color = null)
    {
        var cell = new Panel();
        var label = MakeRoomLabel(text, size, center, color);
        label.Width = S(bounds.Width);
        label.VerticalAlignment = VerticalAlignment.Center;
        cell.Widgets.Add(label);
        RoomPlace(root, cell, bounds);
    }

    private Button RoomButton(Panel root, Rectangle bounds, string text, Action action,
        bool enabled = true, bool primary = false, int size = 38, string? art = null)
    {
        string key = art ?? (primary ? "gold" : "slate");
        var brush = RoomTexture(key);
        RoomShadowImage(root, key, bounds, spread: 2, offsetY: 6, opacity: enabled ? 0.46f : 0.22f, offsetX: 2);

        Label? caption = null;
        if (text.Length != 0)
        {
            caption = MakeRoomLabel(text, size, true, primary ? new Color(42, 24, 12) : RoomInk);
            caption.OverTextColor = primary ? new Color(24, 12, 4) : new Color(255, 245, 220);
            caption.HorizontalAlignment = HorizontalAlignment.Center;
            caption.VerticalAlignment = VerticalAlignment.Center;
        }
        var button = new Button
        {
            Background = brush,
            OverBackground = brush,
            PressedBackground = brush,
            DisabledBackground = brush,
            Opacity = enabled ? 1f : .52f,
            Enabled = enabled,
            Padding = new Thickness(0),
            Content = caption
        };
        if (enabled)
        {
            button.TouchDown += (_, _) => button.Top = SCoord(bounds.Y + 2);
            button.TouchUp += (_, _) => button.Top = SCoord(bounds.Y);
            button.TouchLeft += (_, _) => button.Top = SCoord(bounds.Y);
        }
        button.Click += (_, _) => _menuUpdates.Enqueue(action);
        RoomPlace(root, button, bounds);
        return button;
    }

    private T RoomInput<T>(Panel root, T input, Rectangle bounds, string text, string hint, bool enabled, bool centerText = false)
        where T : TextBox
    {
        input.Font = _roomFont.GetFont(Math.Max(12f, 33 * _roomScale));
        input.Text = text;
        input.HintText = hint;
        input.HintTextEnabled = true;
        input.TextColor = RoomInk;
        input.FocusedTextColor = RoomInk;
        input.OverTextColor = RoomInk;
        input.DisabledTextColor = RoomMuted;
        input.Background = new SolidBrush(new Color(26, 24, 23));
        input.Border = new SolidBrush(RoomLine);
        int border = S(2);
        int padX = S(16);
        input.BorderThickness = new Thickness(border);
        // Myra draws the caret from the content origin even when the text is vertically centered.
        int vertical = Math.Max(S(5), (int)MathF.Round((S(bounds.Height) - input.Font.FontSize) / 2f) - border);
        input.Padding = new Thickness(padX, vertical);
        input.TextVerticalAlignment = VerticalAlignment.Center;
        input.ClipToBounds = true;
        input.Enabled = enabled;
        if (centerText)
        {
            void CenterInput(string value)
            {
                string displayed = input.PasswordField ? new string('•', value.Length) : value;
                int left = Math.Max(padX, (int)MathF.Round((S(bounds.Width) - input.Font.MeasureString(displayed).X) / 2) - border);
                input.Padding = new Thickness(left, vertical, padX, vertical);
            }

            CenterInput(text);
            input.TextChanged += (_, e) => CenterInput(e.NewValue);
        }
        RoomPlace(root, input, bounds);
        return input;
    }

    private void BuildLobbyInvites(Panel root)
    {
        RoomFrame(root, new Rectangle(220, 75, 1232, 806), "Приглашения в игры");
        RoomButton(root, new Rectangle(1144, 189, 217, 63), "Обновить",
            () => _ = RefreshInvitesAsync(showErrors: true), !_roomBusy, size: 30);

        RoomText(root, "От кого", new Rectangle(322, 267, 330, 45), 29, false, RoomMuted);
        RoomText(root, "Комната", new Rectangle(660, 267, 200, 45), 29, true, RoomMuted);
        RoomRule(root, new Rectangle(305, 316, 1056, 2));

        if (_lobbyInvites.Count == 0)
        {
            RoomText(root, "Текущих приглашений нет", new Rectangle(305, 385, 1056, 90), 39, true, RoomMuted);
        }
        else
        {
            for (int i = 0; i < _lobbyInvites.Count && i < 5; i++)
            {
                var invite = _lobbyInvites[i];
                int y = 330 + i * 80;

                RoomText(root, invite.FromUsername, new Rectangle(322, y, 330, 65), 36, false);
                RoomText(root, invite.Code, new Rectangle(660, y, 200, 65), 32);
                RoomButton(root, new Rectangle(880, y + 5, 230, 55), "Войти",
                    () => _ = EnterRoomAsync(invite.Code, create: false),
                    !_roomBusy && !_isConnected, true, size: 28);
                RoomButton(root, new Rectangle(1131, y + 5, 230, 55), "Скрыть",
                    () => { _lobbyInvites.Remove(invite); BuildRoomPage(); }, !_roomBusy, size: 28);
                RoomRule(root, new Rectangle(305, y + 75, 1056, 1));
            }
        }

        RoomNotice(root, new Rectangle(305, 800, 1056, 40),
            _isConnected ? "Чтобы принять приглашение, сначала покиньте текущую комнату." : "");
    }
    private void RoomPlace(Panel parent, Widget widget, Rectangle bounds)
    {
        widget.Left = SCoord(bounds.X);
        widget.Top = SCoord(bounds.Y);
        widget.Width = Math.Max(1, SCoord(bounds.Right) - widget.Left);
        widget.Height = Math.Max(1, SCoord(bounds.Bottom) - widget.Top);
        parent.Widgets.Add(widget);
    }
    
    private void BuildFriendsList(Panel root)
    {
        RoomFrame(root, new Rectangle(220, 75, 1232, 806), "Список друзей");
        
        RoomButton(root, new Rectangle(1144, 189, 217, 63), "Обновить", () => _ = RefreshFriendsAsync(), !_roomBusy, size: 30);

        RoomText(root, "Имя друга", new Rectangle(322, 267, 500, 45), 29, false, RoomMuted);
        RoomText(root, "Статус", new Rectangle(822, 267, 200, 45), 29, true, RoomMuted);
        RoomRule(root, new Rectangle(305, 316, 1056, 2));

        if (_myFriends.Count == 0)
        {
            RoomText(root, "У вас пока нет друзей", new Rectangle(305, 385, 1056, 90), 39, true, RoomMuted);
        }
        else
        {
            for (int i = 0; i < _myFriends.Count && i < 5; i++) // Показываем до 5 друзей на экране
            {
                var friend = _myFriends[i];
                int y = 330 + i * 80;
                
                RoomText(root, friend.Username, new Rectangle(322, y, 500, 65), 36, false);
                
                string statusText = friend.Status switch
                {
                    PresenceStatus.Online => "В сети",
                    PresenceStatus.InLobby => "В лобби",
                    PresenceStatus.InGame => "В игре",
                    _ => "Не в сети"
                };
                Color statusColor = friend.Status == PresenceStatus.Offline ? RoomMuted : RoomGold;
                RoomText(root, statusText, new Rectangle(822, y, 200, 65), 30, true, statusColor);

                bool canInvite = friend.Status == PresenceStatus.Online || friend.Status == PresenceStatus.InLobby;
                RoomButton(root, new Rectangle(1044, y + 5, 317, 55), "Пригласить",
                    () => _ = SendLobbyInviteAsync(friend), !_roomBusy && canInvite, true, size: 28);
                
                RoomRule(root, new Rectangle(305, y + 75, 1056, 1));
            }
        }
        RoomNotice(root, new Rectangle(305, 800, 1056, 40));
    }
    
    private Task SendLobbyInviteAsync(FriendDto friend) =>
        RunRoomRequest("Отправляем приглашение…", async () =>
        {
            if (_networkClient.GameCode is not { } code) return "Вы не в комнате.";
            var result = await _networkClient.InviteFriendAsync(code, friend.UserId, _networkClient.AccountToken);
            return result.Ok ? null : result.Error ?? "Не удалось отправить приглашение.";
        }, () => SetRoomMessage($"Приглашение отправлено игроку {friend.Username}"));

    private void BuildAddFriend(Panel root)
    {
        RoomFrame(root, new Rectangle(220, 75, 1232, 806), "Поиск друзей");

        // Поле ввода
        RoomText(root, "Введите имя игрока", new Rectangle(305, 189, 400, 45), 29, false, RoomMuted);
        var input = RoomInput(root, new TextBox(), new Rectangle(305, 240, 700, 63), _searchQueryDraft, "Например: Иван", !_roomBusy);
        input.TextChanged += (_, e) => _searchQueryDraft = e.NewValue;
        
        // Кнопка поиска
        RoomButton(root, new Rectangle(1025, 240, 336, 63), "Найти", () => _ = SearchFriendsAsync(), !_roomBusy, true, size: 30);

        RoomRule(root, new Rectangle(305, 330, 1056, 2));

        // Результаты поиска
        if (_searchResults.Count == 0)
        {
            RoomText(root, "Здесь появятся результаты поиска", new Rectangle(305, 385, 1056, 90), 39, true, RoomMuted);
        }
        else
        {
            for (int i = 0; i < _searchResults.Count && i < 5; i++)
            {
                var user = _searchResults[i];
                int y = 360 + i * 80;
                
                RoomText(root, user.Username, new Rectangle(322, y, 400, 65), 36, false);
                
                // В зависимости от статуса отношений рисуем разные кнопки
                if (user.Relation == RelationState.Friends)
                {
                    RoomText(root, "Уже в друзьях", new Rectangle(800, y, 250, 65), 30, true, RoomMuted);
                }
                else if (user.Relation == RelationState.RequestSent)
                {
                    RoomText(root, "Заявка отправлена", new Rectangle(800, y, 250, 65), 30, true, RoomMuted);
                }
                else if (user.Relation == RelationState.RequestReceived)
                {
                    RoomText(root, "Хочет добавить вас", new Rectangle(800, y, 250, 65), 30, true, RoomGold);
                    // (Опционально) Тут можно сделать кнопку "Принять"
                }
                else // RelationState.None
                {
                    RoomButton(root, new Rectangle(1050, y + 5, 311, 55), "Добавить", () => 
                    {
                        _ = SendFriendRequestAsync(user.UserId, user.Username);
                    }, !_roomBusy, true, size: 28);
                }
                RoomRule(root, new Rectangle(305, y + 75, 1056, 1));
            }
        }
        RoomNotice(root, new Rectangle(305, 800, 1056, 40));
    }

    private void BuildFriendRequests(Panel root)
    {
        RoomFrame(root, new Rectangle(220, 75, 1232, 806), "Заявки в друзья");
        RoomButton(root, new Rectangle(1144, 189, 217, 63), "Обновить",
            () => _ = RefreshRequestsAsync(showErrors: true), !_roomBusy, size: 30);

        RoomText(root, "От кого", new Rectangle(322, 267, 500, 45), 29, false, RoomMuted);
        RoomRule(root, new Rectangle(305, 316, 1056, 2));

        if (_friendRequests.Count == 0)
        {
            RoomText(root, "Новых заявок нет", new Rectangle(305, 385, 1056, 90), 39, true, RoomMuted);
        }
        else
        {
            for (int i = 0; i < _friendRequests.Count && i < 5; i++)
            {
                var request = _friendRequests[i];
                int y = 330 + i * 80;

                RoomText(root, request.FromUsername, new Rectangle(322, y, 440, 65), 36, false);
                RoomButton(root, new Rectangle(790, y + 5, 280, 55), "Принять",
                    () => _ = RespondToRequestAsync(request, accept: true), !_roomBusy, true, size: 28);
                RoomButton(root, new Rectangle(1081, y + 5, 280, 55), "Отклонить",
                    () => _ = RespondToRequestAsync(request, accept: false), !_roomBusy, size: 28);
                RoomRule(root, new Rectangle(305, y + 75, 1056, 1));
            }

            if (_friendRequests.Count > 5)
                RoomText(root, $"И ещё заявок: {_friendRequests.Count - 5}", new Rectangle(305, 740, 1056, 40), 28, true, RoomMuted);
        }
        RoomNotice(root, new Rectangle(305, 800, 1056, 40));
    }
    
    private Texture2D MakeCircleTexture(int diameter, Color color)
    {
        var texture = new Texture2D(GraphicsDevice, diameter, diameter);
        var pixels = new Color[diameter * diameter];
        float r = diameter / 2f;
        for (int y = 0; y < diameter; y++)
        for (int x = 0; x < diameter; x++)
        {
            float dx = x + .5f - r, dy = y + .5f - r;
            float alpha = Math.Clamp(r - MathF.Sqrt(dx * dx + dy * dy), 0f, 1f);
            pixels[y * diameter + x] = color * alpha;   // premultiplied, как остальные текстуры
        }
        texture.SetData(pixels);
        return texture;
    }
    
private async Task SendFriendRequestAsync(Guid targetId, string username)
{
    SetRoomMessage("Отправляем заявку...");
    var account = _networkClient.AccountToken;
    var result = await _networkClient.SendFriendRequestAsync(targetId, account);
    
    QueueSocialUpdate(account, () =>
    {
        if (result.Ok)
        {
            SetRoomMessage($"Заявка отправлена игроку {username}");
            _ = SearchFriendsAsync(); // Обновляем список, чтобы кнопка "Добавить" пропала
        }
        else
        {
            SetRoomMessage(result.Error ?? "Ошибка", true);
        }
    });
}
    
    
}
