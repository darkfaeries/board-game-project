using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Input;
using Myra;
using System;
using System.Threading.Tasks;
using System.Collections.Concurrent;
using System.Linq;
using GameDomain.Friendship;
using Microsoft.Extensions.Logging.Abstractions;

namespace GameClient
{
    public enum AppState
    {
        MainMenu,
        InGame,
        Tutorial
    }

    public partial class Client : Game
    {
        private GraphicsDeviceManager _graphics;
        private AppState _appState = AppState.MainMenu;
        private GameClient _networkClient;

        private readonly ConcurrentQueue<Action> _menuUpdates = new();

        private bool _isConnected = false;
        private bool _isApplyingClientSizeChanges;
        private int _windowedWidth = 1920;
        private int _windowedHeight = 1080;
        private readonly string _playerName = $"Player-{Guid.NewGuid().ToString("N")[..6].ToUpperInvariant()}";

        private MapScreen _mapScreen = null!;
        private AchievementToastOverlay _achievementToasts = null!;

        // Снимок состояния тянем из хаба и применяем на игровом потоке.
        private GameSnapshot? _pendingSnapshot;
        private volatile bool _snapshotDirty;
        private Task? _snapshotRefresh;

        // Чей сейчас ход и какая фаза: сервер сообщает это только событиями.
        private sealed record CurrentPlayerState(Guid? Id);
        private volatile CurrentPlayerState _currentPlayer = new(null);

        private sealed record PhaseState(TurnPhase Phase, bool RollUsed, int? LastRoll);
        private volatile PhaseState _phaseState = new(TurnPhase.Roll, false, null);
        private sealed record StatusState(GameStatus Status);
        private volatile StatusState _gameStatus = new(GameStatus.WaitingForPlayers);
        private sealed record PendingDiscardsState(Dictionary<Guid, int> Counts);
        private volatile PendingDiscardsState _pendingDiscards = new(new Dictionary<Guid, int>());
        private sealed record WinnerState(Guid? PlayerId);
        private volatile WinnerState _winner = new(null);
        private sealed record PendingTradeState(PendingTradeSnapshot? Trade);
        private volatile PendingTradeState _pendingTrade = new(null);
        private volatile string? _pendingTradeNotice;
        private readonly ConcurrentQueue<AxialCoords> _pendingTribeCollections = new();
        private readonly ConcurrentQueue<(string? GameCode, ExplorerMovedEvent Move)> _explorerMoves = new();
        private List<FriendDto> _myFriends = new();
        private List<UserSearchResultDto> _searchResults = new();
        private string _searchQueryDraft = "";
        private List<FriendRequestDto> _friendRequests = new();
        private List<LobbyInviteDto> _lobbyInvites = new();
        
        private Guid? _myPlayerId;
        private bool _gameStarted;
        private int _gameStartEventPending;

        public Client(GameClient? networkClient = null, bool startWindowed = false, int? windowNumber = null)
        {
            _graphics = new GraphicsDeviceManager(this) { GraphicsProfile = GraphicsProfile.HiDef };
            var displayMode = GraphicsAdapter.DefaultAdapter.CurrentDisplayMode;
            // F11/Alt+Enter returns to a usable window scaled nicely to the monitor's native pixels.
            int targetW = Math.Clamp((int)(displayMode.Width * 0.84f), Math.Min(1280, displayMode.Width), Math.Min(1920, displayMode.Width));
            int targetH = (int)MathF.Round(targetW * 9f / 16f);
            if (targetH > displayMode.Height - 80 && displayMode.Height > 400)
            {
                targetH = displayMode.Height - 80;
                targetW = (int)MathF.Round(targetH * 16f / 9f);
            }
            _windowedWidth = Math.Min(targetW, displayMode.Width);
            _windowedHeight = Math.Min(targetH, displayMode.Height);
            _graphics.PreferredBackBufferWidth = startWindowed ? _windowedWidth : displayMode.Width;
            _graphics.PreferredBackBufferHeight = startWindowed ? _windowedHeight : displayMode.Height;
            _graphics.IsFullScreen = !startWindowed;
            _graphics.HardwareModeSwitch = false;
            _graphics.PreferMultiSampling = !OperatingSystem.IsLinux();

            Content.RootDirectory = "Content";
            IsMouseVisible = true;

            Window.Title = windowNumber is int number ? $"Каменный век · Окно {number}" : "Каменный век";
            Window.AllowUserResizing = true;
            Window.ClientSizeChanged += OnClientSizeChanged;
            Window.KeyDown += OnKeyDown;

            // Укажите URL вашего SignalR хаба
            _networkClient = networkClient ?? new GameClient("http://localhost:5285", NullLogger<GameClient>.Instance);

            _networkClient.RoomNameChanged += () => _snapshotDirty = true;
            _networkClient.PlayerCountChanged += _ => _snapshotDirty = true;
            _networkClient.PlayerReconnected += _ => _snapshotDirty = true;
            _networkClient.RoomConnectionChanged += (state, error) => _menuUpdates.Enqueue(() =>
            {
                if (!_isConnected) return;
                _resourceProductions.Clear();
                _mapScreen.CancelResourceAnimations();
                string message = state switch
                {
                    RoomConnectionState.Connected => "Связь с комнатой восстановлена.",
                    RoomConnectionState.Reconnecting => "Переподключаемся к комнате…",
                    _ => error ?? "Связь с комнатой потеряна."
                };
                if (state == RoomConnectionState.Connected) _snapshotDirty = true;
                if (_appState == AppState.InGame)
                    _mapScreen.ShowMessage(message, isError: state == RoomConnectionState.ReconnectRequired);
                else
                    SetRoomMessage(message, error is not null);
            });

            // Любое игровое событие означает, что состояние на карте пора обновить.
            _networkClient.GameStarted += value =>
            {
                _winner = new WinnerState(null);
                _currentPlayer = new CurrentPlayerState(value.CurrentPlayerId);
                _phaseState = new PhaseState(value.CurrentPhase, false, null);
                _gameStatus = new StatusState(GameStatus.Setup);
                _pendingDiscards = new PendingDiscardsState(new Dictionary<Guid, int>());
                _pendingTrade = new PendingTradeState(null);
                // SignalR callbacks run off the game thread. Let Update perform
                // the UI transition for every client that receives the broadcast.
                System.Threading.Interlocked.Exchange(ref _gameStartEventPending, 1);
                _snapshotDirty = true;
            };
            _networkClient.TurnChanged += value =>
            {
                // Сервер шлёт событие после каждого EndTurn, поэтому фазу двигаем так же, как он.
                _currentPlayer = new CurrentPlayerState(value.NextPlayerId);
                _phaseState = new PhaseState(NextPhase(_phaseState.Phase), false, null);
                _gameStatus = new StatusState(GameStatus.Playing);
                _pendingTrade = new PendingTradeState(null);
                _snapshotDirty = true;
            };
            _networkClient.SetupDiceRolled += () => _snapshotDirty = true;
            _networkClient.InitialPlacementSubmitted += value =>
            {
                _currentPlayer = new CurrentPlayerState(value.NextPlayerId);
                _phaseState = new PhaseState(value.Phase, false, null);
                _gameStatus = new StatusState(value.Status);
                _snapshotDirty = true;
            };
            _networkClient.RollPhaseCompleted += value =>
            {
                if (value.Production is not null)
                    _resourceProductions.Enqueue((_networkClient.GameCode, value));
                _phaseState = new PhaseState(_phaseState.Phase, true, value.DiceRoll);
                _snapshotDirty = true;
            };
            _networkClient.SevenRolled += value =>
            {
                var pending = value.PendingDecisions
                    .Where(decision => decision.DecisionType == nameof(DiscardResourcesDecision) && decision.RequiredCount > 0)
                    .GroupBy(decision => decision.PlayerId)
                    .ToDictionary(group => group.Key, group => group.Max(decision => decision.RequiredCount));
                _pendingDiscards = new PendingDiscardsState(pending);
                _snapshotDirty = true;
            };
            _networkClient.ExplorerCreated += _ => _snapshotDirty = true;
            _networkClient.ExplorationChanged += () => _snapshotDirty = true;
            _networkClient.ExplorerMoved += value =>
            {
                _explorerMoves.Enqueue((_networkClient.GameCode, value));
                _snapshotDirty = true;
            };
            _networkClient.ExplorerConvertedToCamp += value =>
            {
                _pendingTribeCollections.Enqueue(value.NodeCoords);
                _snapshotDirty = true;
            };
            _networkClient.ProgressAdvanced += _ => _snapshotDirty = true;
            _networkClient.PlayerTradeRequested += value =>
            {
                _pendingTrade = new PendingTradeState(new PendingTradeSnapshot(
                    value.TradeId,
                    value.Source,
                    value.Target,
                    new Dictionary<ResourceType, int>(value.Offer),
                    new Dictionary<ResourceType, int>(value.Request)));
                _snapshotDirty = true;
            };
            _networkClient.TradeDecisionSubmitted += value =>
            {
                _pendingTrade = new PendingTradeState(null);
                _pendingTradeNotice = value.IsAccepted ? "Обмен принят!" : "Обмен отклонён.";
                _snapshotDirty = true;
            };
            _networkClient.BankTradeCompleted += _ => _snapshotDirty = true;
            _networkClient.DiscardResourcesSubmitted += value =>
            {
                var pending = new Dictionary<Guid, int>(_pendingDiscards.Counts);
                pending.Remove(value.PlayerId);
                _pendingDiscards = new PendingDiscardsState(pending);
                _snapshotDirty = true;
            };
            _networkClient.WinnerChecked += value =>
            {
                _winner = new WinnerState(value.Id);
                _snapshotDirty = true;
            };
            _networkClient.LobbyInviteReceived += (invite, account) => QueueSocialUpdate(account, () =>
            {
                _lobbyInvites.RemoveAll(i => i.FromUserId == invite.FromUserId);
                _lobbyInvites.Add(invite);
                SetRoomMessage($"{invite.FromUsername} приглашает вас в игру");
            });
            _networkClient.FriendRequestReceived += (request, account) => QueueSocialUpdate(account, () =>
            {
                if (_friendRequests.Any(r => r.RequestId == request.RequestId)) return;
                _friendRequests.Add(request);
                if (_appState == AppState.MainMenu && (_roomPage == RoomPage.Home || _roomPage == RoomPage.Requests))
                    BuildRoomPage();
            });
            _networkClient.AchievementUnlocked += value =>
            {
                if (!string.Equals(value.Username, _networkClient.AuthenticatedUsername, StringComparison.OrdinalIgnoreCase))
                    return;
                _menuUpdates.Enqueue(() =>
                {
                    _achievementToasts?.Enqueue(value);
                    ApplyLiveAchievementUnlock(value);
                });
            };
        }

        protected override void LoadContent()
        {
            MyraEnvironment.Game = this;
            bool isMac = OperatingSystem.IsMacOS();
            MyraEnvironment.DownKeysGetter = down =>
            {
                MyraEnvironment.DefaultDownKeysGetter(down);
                if (isMac)
                {
                    // Myra implements editing shortcuts using Control. Accept Command too.
                    down[(int)Keys.LeftControl] |= down[(int)Keys.LeftWindows];
                    down[(int)Keys.RightControl] |= down[(int)Keys.RightWindows];
                }
                if (IsActive) SdlInput.AddLayoutShortcuts(down);
            };
            LoadRoomUi();

            _mapScreen = new MapScreen(GraphicsDevice, Content);
            _mapScreen.Initialize();
            _mapScreen.LoadContent();
            _achievementToasts = new AchievementToastOverlay(GraphicsDevice);
            Deactivated += (_, _) => _mapScreen.ResetPointerInput();

            _mapScreen.SetupRollRequested += () => _ = RunMapActionAsync(
                _networkClient.RollSetupDiceAsync, "Не удалось бросить кубики для расстановки");
            _mapScreen.RollRequested += () => _ = RollAsync();
            _mapScreen.EndTurnRequested += () => _ = EndTurnAsync();
            _mapScreen.InitialPlacementRequested += coords => _ = RunMapActionAsync(
                () => _networkClient.SubmitInitialPlacementAsync(coords), "Не удалось поставить начальный лагерь");
            _mapScreen.CreateExplorerRequested += coords => _ = RunMapActionAsync(
                () => _networkClient.CreateExplorerAsync(coords), "Не удалось создать исследователя");
            _mapScreen.ConvertExplorerToCampRequested += coords => _ = RunMapActionAsync(
                () => _networkClient.ConvertExplorerToCampAsync(coords), "Не удалось построить лагерь", checkWinner: true);
            _mapScreen.MoveExplorerRequested += route => _ = RunMapActionAsync(
                () => _networkClient.MoveExplorerAsync(route), "Не удалось переместить исследователя", checkWinner: true);
            _mapScreen.ProgressRequested += progressType => _ = RunMapActionAsync(
                () => _networkClient.AdvanceProgressAsync(progressType), "Не удалось повысить параметр", checkWinner: true);
            _mapScreen.ExplorationRequested += (choice, value) => _ = RunMapActionAsync(
                () => _networkClient.ResolveExplorationAsync(choice, value), "Не удалось применить жетон", checkWinner: true);
            _mapScreen.DiscardResourcesRequested += resources => _ = RunMapActionAsync(
                () => _networkClient.DiscardResourcesDecisionAsync(resources),
                "Не удалось сбросить ресурсы");
            _mapScreen.TradeWithPlayerRequested += (targetId, offer, request) => _ = RunMapActionAsync(
                () => _networkClient.TradeWithPlayerAsync(targetId, offer, request), "Не удалось предложить обмен");
            _mapScreen.TradeDecisionRequested += (sourcePlayerId, tradeId, isAccepted) => _ = RunMapActionAsync(
                () => _networkClient.SubmitTradeDecisionAsync(sourcePlayerId, tradeId, isAccepted), "Не удалось ответить на обмен");
            _mapScreen.TradeWithBankRequested += (offer, resource) => _ = RunMapActionAsync(
                () => _networkClient.TradeWithBankAsync(offer, resource), "Не удалось обменять ресурсы");
            _mapScreen.MenuRequested += () => OpenRoomPage(RoomPage.Home);
            _mapScreen.TutorialFinished += () =>
            {
                _mapScreen.StopTutorial();
                OpenRoomPage(RoomPage.Home);
            };
            _mapScreen.ReturnToMainMenuRequested += () => _ = LeaveRoomAsync();
        }

        protected override void UnloadContent()
        {
            Window.TextInput -= OnRoomTextInput;
            _achievementToasts?.Dispose();
            _mapScreen?.UnloadContent();
            base.UnloadContent();
        }

        private static TurnPhase NextPhase(TurnPhase phase) => phase switch
        {
            TurnPhase.Roll => TurnPhase.Trade,
            TurnPhase.Trade => TurnPhase.Actions,
            _ => TurnPhase.Roll,
        };

        protected override void Initialize()
        {
            base.Initialize();
            SyncBackBufferToWindow();
        }

        // Окно 1920x1080 на мониторе меньшего размера обрезается, а backbuffer остаётся
        // 1920x1080: UI рисуется за границей окна и клики по нему не попадают.
        // После создания устройства подгоняем backbuffer под реальную клиентскую область.
        private void SyncBackBufferToWindow()
        {
            if (_graphics.IsFullScreen) return;

            var bounds = Window.ClientBounds;
            if (bounds.Width <= 0 || bounds.Height <= 0) return;

            _windowedWidth = bounds.Width;
            _windowedHeight = bounds.Height;

            if (_graphics.PreferredBackBufferWidth == bounds.Width &&
                _graphics.PreferredBackBufferHeight == bounds.Height)
                return;

            _isApplyingClientSizeChanges = true;
            try
            {
                _graphics.PreferredBackBufferWidth = bounds.Width;
                _graphics.PreferredBackBufferHeight = bounds.Height;
                _graphics.ApplyChanges();
            }
            finally
            {
                _isApplyingClientSizeChanges = false;
            }
        }

        private void OnClientSizeChanged(object? sender, EventArgs e)
        {
            if (_graphics.IsFullScreen) return;

            if (_isApplyingClientSizeChanges)
            {
                return;
            }

            int width = Window.ClientBounds.Width;
            int height = Window.ClientBounds.Height;
            if (width <= 0 || height <= 0)
            {
                return;
            }

            _windowedWidth = width;
            _windowedHeight = height;

            if (_graphics.PreferredBackBufferWidth == width && _graphics.PreferredBackBufferHeight == height)
                return;

            _isApplyingClientSizeChanges = true;
            try
            {
                _graphics.PreferredBackBufferWidth = width;
                _graphics.PreferredBackBufferHeight = height;
                _graphics.ApplyChanges();
            }
            finally
            {
                _isApplyingClientSizeChanges = false;
            }
        }

        private void OnKeyDown(object? sender, InputKeyEventArgs e)
        {
            bool altEnter = (e.Key == Keys.Enter &&
                             (Keyboard.GetState().IsKeyDown(Keys.LeftAlt) ||
                              Keyboard.GetState().IsKeyDown(Keys.RightAlt)));

            if (altEnter || e.Key == Keys.F11)
            {
                ToggleFullscreen();
            }
        }

        private void ToggleFullscreen()
        {
            if (!_graphics.IsFullScreen)
            {
                int width = Window.ClientBounds.Width;
                int height = Window.ClientBounds.Height;
                if (width > 0 && height > 0)
                {
                    _windowedWidth = width;
                    _windowedHeight = height;
                }

                _graphics.IsFullScreen = true;
                _graphics.PreferredBackBufferWidth = GraphicsAdapter.DefaultAdapter.CurrentDisplayMode.Width;
                _graphics.PreferredBackBufferHeight = GraphicsAdapter.DefaultAdapter.CurrentDisplayMode.Height;
            }
            else
            {
                _graphics.IsFullScreen = false;
                _graphics.PreferredBackBufferWidth = _windowedWidth;
                _graphics.PreferredBackBufferHeight = _windowedHeight;
            }

            _graphics.ApplyChanges();
        }

        private void OpenTutorial()
        {
            _roomsRequest?.Cancel();
            _roomsRequest = null;
            _roomDesktop.FocusedKeyboardWidget = null;
            _mapScreen.StartTutorial();
            _appState = AppState.Tutorial;
        }
        protected override void Update(GameTime gameTime)
        {
            SdlInput.SyncDrawableResolution(Window, GraphicsDevice);
            while (_menuUpdates.TryDequeue(out var update)) update();
            if (Interlocked.Exchange(ref _gameStartEventPending, 0) == 1)
            {
                if (_mapScreen.IsTutorialActive)
                    _mapScreen.StopTutorial();
                _gameStarted = true;
                ShowGame();
            }

            if (_appState != AppState.Tutorial)
                PumpSnapshot();

            if (_appState == AppState.InGame)
            {
                _mapScreen.Update(gameTime, IsActive);

                if (GamePad.GetState(PlayerIndex.One).Buttons.Back == ButtonState.Pressed || Keyboard.GetState().IsKeyDown(Keys.Escape))
                {
                    OpenRoomPage(RoomPage.Home);
                }
            }
            else if (_appState == AppState.Tutorial)
            {
                _mapScreen.Update(gameTime, IsActive);
            }
            if (_appState == AppState.MainMenu)
                _mapScreen.ResetPointerInput();
            UpdateSecretAchievementInput();
            _achievementToasts.Update(gameTime);
            base.Update(gameTime);
        }

        // Применяет готовый снимок и, если состояние изменилось, запрашивает новый.
        private void PumpSnapshot()
        {
            while (_pendingTribeCollections.TryDequeue(out var nodeCoords))
                _mapScreen.MarkTribeCollected(nodeCoords);

            if (System.Threading.Interlocked.Exchange(ref _pendingTradeNotice, null) is { } tradeNotice)
                _mapScreen.ShowMessage(tradeNotice, isError: false);

            if (_pendingSnapshot is { } snapshot)
            {
                _pendingSnapshot = null;
                if (snapshot.GameCode == _networkClient.GameCode && _isConnected)
                {
                    _mapScreen.ApplySnapshot(snapshot, _networkClient.DisplayBoard);
                    UpdateRoomRoster(snapshot);
                }
            }

            while (_explorerMoves.TryDequeue(out var move))
                if (move.GameCode == _networkClient.GameCode)
                    _mapScreen.ApplyExplorerMove(move.Move);

            if (!_snapshotDirty || _snapshotRefresh is { IsCompleted: false }) return;

            _snapshotDirty = false;
            _snapshotRefresh = RefreshSnapshotAsync();
        }

        private readonly System.Collections.Concurrent.ConcurrentQueue<(string? GameCode, RollPhaseCompletedEvent Event)> _resourceProductions = new();

        private async Task RefreshSnapshotAsync()
        {
            try
            {
                var gameCode = _networkClient.GameCode;
                var productions = new List<RollPhaseCompletedEvent>();
                while (_resourceProductions.TryDequeue(out var item))
                    if (item.GameCode == gameCode) productions.Add(item.Event);
                var snapshot = await _networkClient.GetSnapshotAsync();
                if (snapshot is null || gameCode != _networkClient.GameCode) return;

                // Свой id ищем по уникальному имени, которое клиент отправляет при входе.
                snapshot.YouPlayerId = snapshot.Players
                    .FirstOrDefault(player => player.Name == _networkClient.AuthenticatedUsername)?.Id;
                _myPlayerId = snapshot.YouPlayerId;
                snapshot.GameCode = gameCode;
                snapshot.Productions = productions.ToArray();

                snapshot.CurrentPlayerId = _currentPlayer.Id;
                snapshot.Status = _gameStatus.Status;
                snapshot.Phase = _phaseState.Phase;
                if (snapshot.Setup is { } setup)
                {
                    snapshot.Status = GameStatus.Setup;
                    snapshot.Phase = setup.Phase;
                    snapshot.CurrentPlayerId = setup.CurrentPlayerId;
                }
                snapshot.RollUsed = _phaseState.RollUsed;
                snapshot.LastRoll = _phaseState.LastRoll;
                snapshot.WinnerPlayerId ??= _winner.PlayerId;
                snapshot.PendingTrade = _pendingTrade.Trade;
                foreach (var player in snapshot.Players)
                    player.DiscardResourcesRequired = _pendingDiscards.Counts.TryGetValue(player.Id, out int required)
                        ? required
                        : null;

                _pendingSnapshot = snapshot;
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"Не удалось получить состояние партии: {ex.Message}");
            }
        }

        // --- Действия игрока в свой ход ---

        private async Task RollAsync()
        {
            if (_myPlayerId is not Guid playerId) return;

            _mapScreen.Busy = true;
            try
            {
                var result = await _networkClient.RollPhaseAsync(playerId);
                if (!result.Ok)
                    _mapScreen.ShowMessage(result.Error ?? "Не удалось бросить кубики");

                _snapshotDirty = true;
            }
            finally
            {
                _mapScreen.Busy = false;
            }
        }

        private async Task EndTurnAsync()
        {
            _mapScreen.Busy = true;
            try
            {
                var result = await _networkClient.EndTurnAsync();
                if (!result.Ok)
                    _mapScreen.ShowMessage(result.Error ?? "Не удалось завершить ход");

                _snapshotDirty = true;
            }
            finally
            {
                _mapScreen.Busy = false;
            }
        }

        private async Task RunMapActionAsync(
            Func<Task<(bool Ok, string? Error)>> action,
            string fallbackError,
            bool checkWinner = false)
        {
            if (_mapScreen.Busy) return;

            _mapScreen.Busy = true;
            try
            {
                var result = await action();
                if (!result.Ok)
                    _mapScreen.ShowMessage(result.Error ?? fallbackError);
                else if (checkWinner)
                    _ = _networkClient.CheckWinnerAsync();

                _snapshotDirty = true;
            }
            finally
            {
                _mapScreen.Busy = false;
            }
        }

        protected override void Draw(GameTime gameTime)
        {
            if (_appState == AppState.MainMenu)
            {
                DrawRoomUi();
            }
            else if (_appState is AppState.InGame or AppState.Tutorial)
            {
                _mapScreen.Draw(gameTime);
            }

            _achievementToasts.Draw();
            base.Draw(gameTime);
        }
    }
}
