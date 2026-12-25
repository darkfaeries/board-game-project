using GameDomain.Friendship;
using System.Globalization;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Input;
using Myra;
using Myra.Graphics2D.UI;

namespace GameClient;

public partial class Client
{
    private enum RoomPage { Home, Games, Join, Create, Lobby, Settings, Registration, AccountLogin, Friends, AddFriend, Requests, Invites, Achievements, Leaderboard }
    private enum MapChoice { Random, Earth, Standard }

    private static readonly Rectangle RoomDesign = new(0, 0, 1672, 941);
    private Desktop _roomDesktop = null!;
    private RenderTarget2D _roomCanvas = null!;
    private SpriteBatch _roomBatch = null!;
    private Rectangle _roomViewport;
    private float _roomScale = 1f;
    private RoomPage _roomPage;
    private RoomPage _joinReturnPage;
    private RoomPage _createReturnPage;
    private SessionCodeInput? _roomCodeInput;
    private IReadOnlyList<PlayerSnapshot> _roomPlayers = Array.Empty<PlayerSnapshot>();
    private IReadOnlyList<RoomListing> _listedRooms = Array.Empty<RoomListing>();
    private CancellationTokenSource? _roomsRequest;
    private int _roomListPage;
    // The current server only offers open rooms with the standard map.
    private bool _roomBusy;
    private bool _ownsRoom;
    private bool _useModelBot;
    private MapChoice _mapDraft;
    private string _mapSeedDraft = "";
    private string _roomMessage = "";
    private bool _roomMessageError;
    private string _roomNameDraft = "";
    private string _localRoomName = "";

    private string RoomDisplayName => string.IsNullOrWhiteSpace(_localRoomName)
        ? $"Комната {_networkClient.GameCode}" : _localRoomName;

    private void LoadRoomUi()
    {
        LoadRoomArt();
        UpdateRoomViewportAndCanvas(rebuildPage: false);
        _roomBatch = new SpriteBatch(GraphicsDevice);
        _roomDesktop = new Desktop { BoundsFetcher = () => new Rectangle(0, 0, _roomCanvas.Width, _roomCanvas.Height), HasExternalTextInput = true };
        Window.TextInput += OnRoomTextInput;
        MyraEnvironment.MouseInfoGetter = () =>
        {
            var mouse = MyraEnvironment.DefaultMouseInfoGetter();
            var point = WindowPointer.InViewport(GraphicsDevice);
            mouse.Position = IsActive && _roomViewport.Contains(point)
                ? new Point(point.X - _roomViewport.X, point.Y - _roomViewport.Y)
                : new Point(-1, -1);
            return mouse;
        };
        _roomDesktop.KeyDown += (_, e) =>
        {
            bool shortcut = _roomDesktop.IsKeyDown(Keys.LeftControl) || _roomDesktop.IsKeyDown(Keys.RightControl);
            bool alt = _roomDesktop.IsKeyDown(Keys.LeftAlt) || _roomDesktop.IsKeyDown(Keys.RightAlt);
            if (alt) return;
            if (shortcut && e.Data == Keys.C && _roomPage == RoomPage.Lobby)
                _menuUpdates.Enqueue(CopyRoomCode);
            if (!shortcut && e.Data == Keys.Escape)
                _menuUpdates.Enqueue(RoomBack);
            if (!shortcut && e.Data == Keys.Enter && _roomPage == RoomPage.Join && _roomCodeInput?.IsKeyboardFocused == true)
                _menuUpdates.Enqueue(() => JoinFromCode(_roomCodeInput?.Text));
            if (!shortcut && e.Data == Keys.Enter &&
                (_accountLoginInput?.IsKeyboardFocused == true || _accountPasswordInput?.IsKeyboardFocused == true))
                _menuUpdates.Enqueue(SubmitAccountForm);
        };
        OpenRoomPage(RoomPage.Home);
    }

    private void OnRoomTextInput(object? sender, TextInputEventArgs args)
    {
        if (IsActive && _appState == AppState.MainMenu && !_roomBusy && !char.IsControl(args.Character))
            _roomDesktop.OnChar(args.Character);
    }

    private void UpdateRoomViewportAndCanvas(bool rebuildPage)
    {
        var viewport = GraphicsDevice.Viewport;
        float scale = Math.Min((float)viewport.Width / RoomDesign.Width, (float)viewport.Height / RoomDesign.Height);
        int width = Math.Max(1, (int)MathF.Round(RoomDesign.Width * scale));
        int height = Math.Max(1, (int)MathF.Round(RoomDesign.Height * scale));
        _roomViewport = new Rectangle((viewport.Width - width) / 2, (viewport.Height - height) / 2, width, height);

        if (_roomCanvas is not null && _roomCanvas.Width == width && _roomCanvas.Height == height)
            return;

        _roomCanvas?.Dispose();
        _roomCanvas = new RenderTarget2D(GraphicsDevice, width, height);
        _roomScale = (float)width / RoomDesign.Width;
        if (rebuildPage) BuildRoomPage();
    }

    private void DrawRoomUi()
    {
        UpdateRoomViewportAndCanvas(rebuildPage: true);

        GraphicsDevice.SetRenderTarget(_roomCanvas);
        GraphicsDevice.Clear(Color.Black);
        _roomDesktop.Render();
        GraphicsDevice.SetRenderTarget(null);
        GraphicsDevice.Clear(new Color(17, 15, 13));
        _roomBatch.Begin(samplerState: SamplerState.LinearClamp);
        _roomBatch.Draw(_roomCanvas, _roomViewport, Color.White);
        _roomBatch.End();
    }

    private void OpenRoomPage(RoomPage page)
    {
        if (_roomPage == RoomPage.Games && page != RoomPage.Games)
        {
            _roomsRequest?.Cancel();
            _roomsRequest = null;
        }
        if (_roomPage == RoomPage.Achievements && page != RoomPage.Achievements)
            CancelAchievementsRequest();
        if (_roomPage == RoomPage.Leaderboard && page != RoomPage.Leaderboard)
            CancelLeaderboardRequest();
        _roomPage = page;
        _appState = AppState.MainMenu;
        _roomMessage = "";
        _roomMessageError = false;
        BuildRoomPage();
        if (page == RoomPage.Home || page == RoomPage.Requests)
        {
            _ = RefreshRequestsAsync(showErrors: page == RoomPage.Requests);
        }
        if (page == RoomPage.Home || page == RoomPage.Invites)
        {
            _ = RefreshInvitesAsync(showErrors: page == RoomPage.Invites);
        }
        if (page == RoomPage.Friends || page == RoomPage.AddFriend)
            _ = RefreshFriendsAsync();
    }

    private void ShowGame()
    {
        _roomsRequest?.Cancel();
        _roomsRequest = null;
        CancelAchievementsRequest();
        CancelLeaderboardRequest();
        _roomDesktop.FocusedKeyboardWidget = null;
        _mapScreen.ResetPointerInput();
        _appState = AppState.InGame;
    }

    private void RoomBack()
    {
        if (_roomBusy) return;
        switch (_roomPage)
        {
            case RoomPage.Lobby:
                _ = LeaveRoomAsync();
                break;
            case RoomPage.Settings:
                OpenRoomPage(RoomPage.Lobby);
                break;
            case RoomPage.Join:
                OpenRoomPage(_joinReturnPage);
                if (_joinReturnPage == RoomPage.Games && _listedRooms.Count == 0) RefreshRoomList();
                break;
            case RoomPage.Create:
                OpenRoomPage(_createReturnPage);
                if (_createReturnPage == RoomPage.Games && _listedRooms.Count == 0) RefreshRoomList();
                break;
            case RoomPage.Games:
            case RoomPage.Registration:
            case RoomPage.AccountLogin:
            case RoomPage.Achievements:
            case RoomPage.Leaderboard:
                OpenRoomPage(RoomPage.Home);
                break;
            case RoomPage.Home when _gameStarted:
                ShowGame();
                break;
            case RoomPage.Friends:
                OpenRoomPage(RoomPage.Lobby);
                break;
            case RoomPage.AddFriend:
                OpenRoomPage(RoomPage.Home);
                break;
            case RoomPage.Requests:
                OpenRoomPage(RoomPage.Home);
                break;
            case RoomPage.Invites:
                OpenRoomPage(RoomPage.Home);
                break;
        }
    }

    private void OpenGameList()
    {
        _roomFilter = 0;
        _roomListPage = 0;
        OpenRoomPage(RoomPage.Games);
        RefreshRoomList();
    }

    private async void RefreshRoomList()
    {
        _roomsRequest?.Cancel();
        var request = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        _roomsRequest = request;
        SetRoomMessage("Загружаем комнаты…");
        IReadOnlyList<RoomListing>? rooms = null;
        string? error = null;
        try
        {
            var auth = await _networkClient.AuthenticateGuestAsync(_playerName, request.Token);
            if (auth.Ok)
                rooms = await _networkClient.GetRoomsAsync(request.Token);
            else
                error = auth.Error ?? "Не удалось подключиться к серверу.";
        }
        catch (OperationCanceledException)
        {
            error = "Сервер не ответил вовремя. Обновите список.";
        }
        catch (Exception)
        {
            error = "Не удалось загрузить список игр.";
        }

        _menuUpdates.Enqueue(() =>
        {
            try
            {
                if (_roomsRequest != request) return;
                _roomsRequest = null;
                if (rooms is not null)
                {
                    _listedRooms = rooms;
                    _roomListPage = 0;
                }
                SetRoomMessage(error ?? "", error is not null);
            }
            finally
            {
                request.Dispose();
            }
        });
    }

    private async Task RefreshFriendsAsync()
    {
        SetRoomMessage("Загружаем друзей...");
        var account = _networkClient.AccountToken;
        var result = await _networkClient.GetFriendsAsync(account);
    
        QueueSocialUpdate(account, () =>
        {
            if (result.Ok)
            {
                _myFriends = result.Value ?? new List<FriendDto>();
                SetRoomMessage("");
            }
            else
            {
                SetRoomMessage(result.Error ?? "Ошибка загрузки друзей", true);
            }
            BuildRoomPage();
        });
    }
    
    private void OpenCreate()
    {
        _createReturnPage = _roomPage;
        _mapDraft = MapChoice.Standard;
        _mapSeedDraft = "";
        _roomNameDraft = "";
        OpenRoomPage(RoomPage.Create);
    }

    private void OpenSettings()
    {
        _roomNameDraft = _localRoomName;
        OpenRoomPage(RoomPage.Settings);
    }

    private void OpenJoin()
    {
        _joinReturnPage = _roomPage;
        OpenRoomPage(RoomPage.Join);
    }

    private void JoinFromCode(string? code)
    {
        if (_roomBusy || code?.Length != SessionCodeInput.CodeLength) return;
        _ = EnterRoomAsync(code, create: false);
    }

    private async Task EnterRoomAsync(string? code, bool create)
    {
        if (_roomBusy || _isConnected) return;
        _roomsRequest?.Cancel();
        _roomsRequest = null;
        string name = create ? _roomNameDraft.Trim() : "";
        if (!ValidateRoomName(name)) return;

        int? seed = null;
        if (create && _mapDraft == MapChoice.Random && !string.IsNullOrWhiteSpace(_mapSeedDraft))
        {
            if (!int.TryParse(_mapSeedDraft, NumberStyles.Integer, CultureInfo.InvariantCulture, out int parsedSeed))
            {
                SetRoomMessage("Введите seed от −2147483648 до 2147483647.", true);
                return;
            }
            seed = parsedSeed;
        }

        bool nameSaved = false;
        await RunRoomRequest(create ? "Создаём комнату…" : "Подключаемся…", async () =>
        {
            var auth = await _networkClient.AuthenticateGuestAsync(_playerName);
            if (!auth.Ok) return auth.Error ?? "Не удалось войти в игру.";
            if (create)
            {
                var created = await _networkClient.CreateSessionAsync(_mapDraft switch
                {
                    MapChoice.Random => MapType.BySeed,
                    MapChoice.Earth => MapType.Earth,
                    _ => MapType.Classic
                }, seed);
                if (!created.Ok) return created.Error ?? "Не удалось создать комнату.";
                code = _networkClient.GameCode;
            }
            if (string.IsNullOrEmpty(code)) return "Сервер не вернул код комнаты.";
            var joined = await _networkClient.ConnectAsync(code, _playerName);
            if (!joined.IsSuccess) return joined.Error ?? "Не удалось подключиться к комнате.";
            nameSaved = name.Length == 0 || await _networkClient.SetRoomNameAsync(name);
            return null;
        }, () =>
        {
            _isConnected = true;
            _ownsRoom = create;
            _useModelBot = true;
            _localRoomName = nameSaved ? name : "";
            _snapshotDirty = true;
            _lobbyInvites.Clear();
            OpenRoomPage(RoomPage.Lobby);
            if (!nameSaved) SetRoomMessage("Не удалось сохранить название комнаты.", true);
        });
    }

    private bool ValidateRoomName(string name)
    {
        if (name.Length <= GameConstants.MaxRoomNameLength) return true;
        SetRoomMessage($"Максимальная длина названия — {GameConstants.MaxRoomNameLength} символов.", true);
        return false;
    }

    private Task SaveRoomNameAsync()
    {
        string name = _roomNameDraft.Trim();
        if (!ValidateRoomName(name)) return Task.CompletedTask;
        return RunRoomRequest("Сохраняем название…", async () =>
            await _networkClient.SetRoomNameAsync(name) ? null : "Не удалось сохранить название комнаты.", () =>
        {
            _localRoomName = name;
            _snapshotDirty = true;
            OpenRoomPage(RoomPage.Lobby);
        });
    }

    private Task AddRoomBotAsync(bool useModel = false)
    {
        if (!_ownsRoom || _gameStarted || _networkClient.PlayerCount >= GameConstants.MaxPlayers)
            return Task.CompletedTask;
        return RunRoomRequest("Добавляем бота…", async () =>
        {
            var result = await _networkClient.AddBotAsync(useModel);
            return result.Ok ? null : result.Error ?? "Не удалось добавить бота.";
        }, () => _snapshotDirty = true);
    }

    private Task StartRoomGameAsync()
    {
        if (!_ownsRoom || _gameStarted || _networkClient.PlayerCount < GameConstants.MinPlayers)
            return Task.CompletedTask;
        return RunRoomRequest("Начинаем игру…", async () =>
        {
            var result = await _networkClient.StartGameAsync();
            return result.Ok ? null : result.Error ?? "Не удалось начать игру.";
        });
    }

    private Task RetryRoomConnectionAsync()
    {
        if (_networkClient.RoomConnection != RoomConnectionState.ReconnectRequired ||
            _networkClient.GameCode is not { } code)
            return Task.CompletedTask;
        return RunRoomRequest("Переподключаемся к комнате…", async () =>
        {
            var result = await _networkClient.ReconnectAsync(code);
            return result.Ok ? null : result.Error ?? "Связь с комнатой потеряна.";
        });
    }

    private Task LeaveRoomAsync() => RunRoomRequest("Выходим из комнаты…", async () =>
    {
        await _networkClient.DisconnectAsync();
        return null;
    }, ResetRoom);

    private async Task RunRoomRequest(string progress, Func<Task<string?>> request, Action? success = null)
    {
        if (_roomBusy) return;
        _roomBusy = true;
        SetRoomMessage(progress);
        string? error;
        try { error = await request(); }
        catch (Exception) { error = "Не удалось связаться с сервером."; }
        _menuUpdates.Enqueue(() =>
        {
            _roomBusy = false;
            SetRoomMessage(error ?? "", error is not null);
            if (error is null) success?.Invoke();
        });
    }

    private void ResetRoom()
    {
        _isConnected = _ownsRoom = _gameStarted = false;
        _gameStartEventPending = 0;
        _snapshotDirty = false;
        _myPlayerId = null;
        _pendingSnapshot = null;
        _pendingTradeNotice = null;
        _pendingTrade = new PendingTradeState(null);
        _winner = new WinnerState(null);
        _currentPlayer = new CurrentPlayerState(null);
        _phaseState = new PhaseState(TurnPhase.Roll, false, null);
        _gameStatus = new StatusState(GameStatus.WaitingForPlayers);
        _pendingDiscards = new PendingDiscardsState(new Dictionary<Guid, int>());
        _pendingTribeCollections.Clear();
        _explorerMoves.Clear();
        _resourceProductions.Clear();
        _roomPlayers = Array.Empty<PlayerSnapshot>();
        _localRoomName = "";
        _mapScreen.Reset();
        OpenRoomPage(RoomPage.Home);
    }

    private void UpdateRoomRoster(GameSnapshot snapshot)
    {
        bool changed = !_roomPlayers.Select(p => (p.Id, p.Name, p.Color))
            .SequenceEqual(snapshot.Players.Select(p => (p.Id, p.Name, p.Color)));
        if (snapshot.RoomName is { } name && name != _localRoomName)
        {
            _localRoomName = name;
            changed = true;
        }
        _roomPlayers = snapshot.Players;
        if (changed && _appState == AppState.MainMenu && _roomPage == RoomPage.Lobby)
            BuildRoomPage();
    }

    private void CopyRoomCode()
    {
        if (_networkClient.GameCode is { } code && SdlInput.TryCopy(code))
            SetRoomMessage("Код скопирован");
    }

    private void SetRoomMessage(string message, bool error = false)
    {
        _roomMessage = message;
        _roomMessageError = error;
        if (_appState == AppState.MainMenu) BuildRoomPage();
    }
    private void OpenFriends()
    {
        OpenRoomPage(RoomPage.Friends);
    }
    
    private async Task SearchFriendsAsync()
    {
        if (string.IsNullOrWhiteSpace(_searchQueryDraft))
        {
            SetRoomMessage("Имя не может быть пустым", true);
            return;
        }

        SetRoomMessage("Ищем...");
        var account = _networkClient.AccountToken;
        var result = await _networkClient.SearchUsersAsync(_searchQueryDraft, account);
    
        QueueSocialUpdate(account, () =>
        {
            if (result.Ok)
            {
                _searchResults = result.Value ?? new List<UserSearchResultDto>();
                SetRoomMessage(_searchResults.Count == 0 ? "Никого не нашли" : "");
            }
            else
            {
                SetRoomMessage(result.Error ?? "Ошибка поиска", true);
            }
            BuildRoomPage();
        });
    }
    
    private async Task RefreshRequestsAsync(bool showErrors)
    {
        if (!_networkClient.IsSignedInToAccount) return;
        var account = _networkClient.AccountToken;
        var result = await _networkClient.GetFriendRequestsAsync(account);

        QueueSocialUpdate(account, () =>
        {
            if (result.Ok) _friendRequests = result.Value ?? new List<FriendRequestDto>();
            else if (showErrors) SetRoomMessage(result.Error ?? "Не удалось загрузить заявки", true);

            if (_appState == AppState.MainMenu && (_roomPage == RoomPage.Home || _roomPage == RoomPage.Requests))
                BuildRoomPage();
        });
    }

    private async Task RespondToRequestAsync(FriendRequestDto request, bool accept)
    {
        SetRoomMessage(accept ? "Принимаем заявку..." : "Отклоняем заявку...");
        var account = _networkClient.AccountToken;
        var result = accept
            ? await _networkClient.AcceptFriendRequestAsync(request.RequestId, account)
            : await _networkClient.DeclineFriendRequestAsync(request.RequestId, account);

        QueueSocialUpdate(account, () =>
        {
            if (result.Ok)
            {
                _friendRequests.RemoveAll(r => r.RequestId == request.RequestId);
                SetRoomMessage(accept ? $"{request.FromUsername} теперь в друзьях" : "Заявка отклонена");
            }
            else
            {
                SetRoomMessage(result.Error ?? "Ошибка", true);
            }
            BuildRoomPage();
        });
    }
    
    private async Task RefreshInvitesAsync(bool showErrors)
    {
        if (_lobbyInvites.Count == 0) return;

        var account = _networkClient.AccountToken;
        IReadOnlyList<RoomListing>? rooms = null;
        try
        {
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(account);
            cts.CancelAfter(TimeSpan.FromSeconds(15));
            rooms = await _networkClient.GetRoomsAsync(cts.Token);
        }
        catch (Exception) { }

        QueueSocialUpdate(account, () =>
        {
            if (rooms is not null)
            {
                var open = new HashSet<string>(rooms.Select(r => r.Code), StringComparer.OrdinalIgnoreCase);
                _lobbyInvites.RemoveAll(i => !open.Contains(i.Code));
            }
            else if (showErrors)
            {
                SetRoomMessage("Не удалось проверить приглашения.", true);
            }

            if (_appState == AppState.MainMenu && (_roomPage == RoomPage.Home || _roomPage == RoomPage.Invites))
                BuildRoomPage();
        });
    }
    
    
}

public sealed record RoomListing(string Code, int Players, string? Name)
{
    public string DisplayName => string.IsNullOrWhiteSpace(Name) || Name == Code ? $"Комната {Code}" : Name;
}
