using FontStashSharp;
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
            ("difficulty-track", "rooms/difficulty-track.png"), ("difficulty-stone", "rooms/difficulty-stone.png"),
            ("blue", "painted/portrait-blue.png"), ("green", "painted/portrait-green.png"),
            ("red", "painted/portrait-red.png"), ("yellow", "painted/portrait-yellow.png"),
            ("map-random", "rooms/map-random.png"), ("map-earth", "rooms/map-earth.png"),
            ("map-standard", "rooms/map-standard.png")
        };
        foreach (var (key, file) in textures)
            _roomArt.Add(key, Texture2D.FromFile(GraphicsDevice, System.IO.Path.Combine(assets, file),
                DefaultColorProcessors.PremultiplyAlpha));
        _roomFont = new FontSystem();
        _roomFont.AddFont(File.ReadAllBytes(System.IO.Path.Combine(assets, "painted/Alegreya-Bold.ttf")));
    }

    private void BuildRoomPage()
    {
        _roomDesktop.FocusedKeyboardWidget = null;
        _roomCodeInput = null;
        _accountLoginInput = _accountPasswordInput = null;
        var root = new Panel { Background = RoomTexture("background") };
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
        }
        if (_roomPage != RoomPage.Home)
            RoomButton(root, new Rectangle(24, 20, 220, 78), "", RoomBack, !_roomBusy, art: "back");
        _roomDesktop.Root = root;
        if (!_roomBusy)
            _roomDesktop.FocusedKeyboardWidget = _roomCodeInput ??
                (_accountLoginDraft.Length == 0 ? _accountLoginInput : _accountPasswordInput);
    }

    private void BuildRoomHome(Panel root)
    {
        RoomImage(root, "frame", new Rectangle(396, 95, 880, 750));
        RoomImage(root, "title", new Rectangle(561, 142, 550, 210));
        if (_isConnected)
        {
            if (_networkClient.RoomConnection == RoomConnectionState.Connected)
                RoomButton(root, new Rectangle(586, 379, 500, 94), _gameStarted ? "Продолжить игру" : "Вернуться в лобби",
                    () => { if (_gameStarted) ShowGame(); else OpenRoomPage(RoomPage.Lobby); }, !_roomBusy, true);
            else
                RoomConnectionButton(root, new Rectangle(586, 379, 500, 94));
            RoomButton(root, new Rectangle(586, 485, 500, 82), "Покинуть комнату", () => _ = LeaveRoomAsync(), !_roomBusy);
        }
        else
        {
            DrawHomeAccount(root);
            RoomButton(root, new Rectangle(556, 373, 560, 92), "Список игр", OpenGameList, !_roomBusy, true);
            RoomButton(root, new Rectangle(556, 474, 560, 84), "Создать комнату", OpenCreate, !_roomBusy);
            RoomButton(root, new Rectangle(556, 567, 560, 84), "Войти по коду", OpenJoin, !_roomBusy);
        }
        RoomButton(root, new Rectangle(636, 680, 400, 76), "Выйти", Exit, !_roomBusy);
        RoomNotice(root, new Rectangle(440, 768, 792, 46));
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
            RoomText(root, $"Комната {room.Code}", new Rectangle(322, y, 415, 73), 36, false);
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
        RoomText(root, RoomDisplayName, new Rectangle(238, 195, 604, 65), 43, false);
        RoomText(root, "Открытая комната", new Rectangle(851, 202, 292, 55), 30, true, RoomMuted);
        RoomButton(root, new Rectangle(1147, 193, 282, 65), $"Код: {_networkClient.GameCode}", CopyRoomCode,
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
            _roomNameDraft, "Название видно в вашем окне", !_roomBusy);
        name.TextChanged += (_, e) => _roomNameDraft = e.NewValue;
        int accessY = create ? 570 : 308;
        if (create)
        {
            RoomText(root, "Тип карты", new Rectangle(343, 281, 986, 43), 35, false);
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
        }

        RoomText(root, "Доступ", new Rectangle(343, accessY, 986, 40), 35, false);
        RoomAccessChoice(root, new Rectangle(343, accessY + 45, 476, 59), "Открытая", false);
        RoomAccessChoice(root, new Rectangle(851, accessY + 45, 478, 59), "Приватная", true);
        if (_privateDraft)
            RoomInput(root, new TextBox { PasswordField = true }, new Rectangle(343, accessY + 114, 986, 50),
                "", "Пароль будет доступен после обновления сервера", false);

        string hint = _privateDraft ? "Сервер пока поддерживает только открытые комнаты." :
            create && _mapDraft != MapChoice.Standard ? "Сервер пока запускает только стандартную карту." :
            "Название комнаты видно только в вашем окне.";
        RoomNotice(root, new Rectangle(343, _privateDraft && create ? 733 : 707, 986, 43), hint);
        bool canSave = !_roomBusy && !_privateDraft && (!create || _mapDraft == MapChoice.Standard);
        RoomButton(root, new Rectangle(340, 784, 433, 77), "Отмена", RoomBack, !_roomBusy);
        RoomButton(root, new Rectangle(871, 784, 461, 77), create ? "Создать комнату" : "Сохранить",
            () =>
            {
                if (create) _ = EnterRoomAsync(null, create: true);
                else
                {
                    _localRoomName = _roomNameDraft.Trim();
                    OpenRoomPage(RoomPage.Lobby);
                }
            }, canSave, true);
    }

    private void RoomAccessChoice(Panel root, Rectangle bounds, string title, bool isPrivate)
    {
        var card = RoomCard(_privateDraft == isPrivate);
        RoomText(card, title, new Rectangle(0, 0, bounds.Width, bounds.Height), 34);
        RoomChoice(root, card, bounds, () =>
        {
            _privateDraft = isPrivate;
            BuildRoomPage();
        });
    }

    private void RoomChoice(Panel root, Panel card, Rectangle bounds, Action action)
    {
        var button = new Button { Content = card, Enabled = !_roomBusy, Padding = new Thickness(0) };
        button.Click += (_, _) => _menuUpdates.Enqueue(action);
        RoomPlace(root, button, bounds);
    }

    private void RoomFrame(Panel root, Rectangle bounds, string title)
    {
        RoomImage(root, "frame", bounds);
        RoomText(root, title, new Rectangle(bounds.X + 63, bounds.Y + 32, bounds.Width - 126, 87), 65);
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

    private static void RoomRule(Panel root, Rectangle bounds) =>
        RoomPlace(root, new Panel { Background = new SolidBrush(RoomGold * .65f) }, bounds);

    private static Panel RoomCard(bool selected = false) => new()
    {
        Background = new SolidBrush(RoomSlate),
        Border = new SolidBrush(selected ? RoomGold : RoomLine),
        BorderThickness = new Thickness(selected ? 3 : 2)
    };

    private Label MakeRoomLabel(string text, int size, bool center, Color? color) => new()
    {
        Text = text,
        Font = _roomFont.GetFont(size),
        TextColor = color ?? RoomInk,
        TextAlign = center ? FontStashSharp.RichText.TextHorizontalAlignment.Center :
            FontStashSharp.RichText.TextHorizontalAlignment.Left,
        Wrap = true
    };

    private void RoomText(Panel root, string text, Rectangle bounds, int size, bool center = true, Color? color = null)
    {
        var cell = new Panel();
        var label = MakeRoomLabel(text, size, center, color);
        label.Width = bounds.Width;
        label.VerticalAlignment = VerticalAlignment.Center;
        cell.Widgets.Add(label);
        RoomPlace(root, cell, bounds);
    }

    private Button RoomButton(Panel root, Rectangle bounds, string text, Action action,
        bool enabled = true, bool primary = false, int size = 38, string? art = null)
    {
        var brush = RoomTexture(art ?? (primary ? "gold" : "slate"));
        Label? caption = null;
        if (text.Length != 0)
        {
            caption = MakeRoomLabel(text, size, true, primary ? new Color(42, 24, 12) : RoomInk);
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
        button.Click += (_, _) => _menuUpdates.Enqueue(action);
        RoomPlace(root, button, bounds);
        return button;
    }

    private T RoomInput<T>(Panel root, T input, Rectangle bounds, string text, string hint, bool enabled, bool centerText = false)
        where T : TextBox
    {
        input.Font = _roomFont.GetFont(33);
        input.Text = text;
        input.HintText = hint;
        input.HintTextEnabled = true;
        input.TextColor = RoomInk;
        input.FocusedTextColor = RoomInk;
        input.OverTextColor = RoomInk;
        input.DisabledTextColor = RoomMuted;
        input.Background = new SolidBrush(new Color(26, 24, 23));
        input.Border = new SolidBrush(RoomLine);
        const int border = 2;
        input.BorderThickness = new Thickness(border);
        // Myra draws the caret from the content origin even when the text is vertically centered.
        int vertical = Math.Max(5, (int)MathF.Round((bounds.Height - input.Font.FontSize) / 2f) - border);
        input.Padding = new Thickness(16, vertical);
        input.TextVerticalAlignment = VerticalAlignment.Center;
        input.ClipToBounds = true;
        input.Enabled = enabled;
        if (centerText)
        {
            void CenterInput(string value)
            {
                string displayed = input.PasswordField ? new string('•', value.Length) : value;
                int left = Math.Max(16, (int)MathF.Round((bounds.Width - input.Font.MeasureString(displayed).X) / 2) - border);
                input.Padding = new Thickness(left, vertical, 16, vertical);
            }

            CenterInput(text);
            input.TextChanged += (_, e) => CenterInput(e.NewValue);
        }
        RoomPlace(root, input, bounds);
        return input;
    }

    private static void RoomPlace(Panel parent, Widget widget, Rectangle bounds)
    {
        widget.Left = bounds.X;
        widget.Top = bounds.Y;
        widget.Width = bounds.Width;
        widget.Height = bounds.Height;
        parent.Widgets.Add(widget);
    }
}
