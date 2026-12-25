using Microsoft.AspNetCore.SignalR;
using Microsoft.AspNetCore.SignalR.Client;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text.Json;
using GameDomain.Friendship;


namespace GameClient;

public class GameClient : IAsyncDisposable
{
    private readonly string _baseUrl;
    private readonly ILogger<GameClient> _logger;
    private HubConnection? _hub;
    private bool _hasJoinedSession;
    private volatile RoomConnectionState _roomConnection = RoomConnectionState.Connected;
    private readonly HttpClient _httpClient;
    private string? _accessToken;
    private readonly SemaphoreSlim _authenticationGate = new(1, 1);
    private CancellationTokenSource _accountRequests = new();
    public CancellationToken AccountToken { get; private set; }

    public BoardState? DisplayBoard { get; private set; }
    public string? GameCode { get; private set; }
    public string? AuthenticatedUsername { get; private set; }
    public bool IsSignedInToAccount { get; private set; }
    public int PlayerCount { get; private set; }
    public bool IsConnected => _hub?.State == HubConnectionState.Connected;
    public RoomConnectionState RoomConnection => _roomConnection;

    public event Action? RoomNameChanged;
    public event Action<int>? PlayerCountChanged;
    public event Action<List<PlayerDto>>? PlayerListChanged;
    public event Action<GameStartedEvent>? GameStarted;
    public event Action? SetupDiceRolled;
    public event Action<TurnChangedEvent>? TurnChanged;
    public event Action<SevenRolledEvent>? SevenRolled;
    public event Action<DiscardResourcesSubmittedEvent>? DiscardResourcesSubmitted;
    public event Action<TradeDecisionSubmittedEvent>? TradeDecisionSubmitted;
    public event Action<RollPhaseCompletedEvent>? RollPhaseCompleted;
    public event Action<PlayerTradeRequestedEvent>? PlayerTradeRequested;
    public event Action<BankTradeCompletedEvent>? BankTradeCompleted;
    public event Action<ExplorerCreatedEvent>? ExplorerCreated;
    public event Action? ExplorationChanged;
    public event Action<ExplorerMovedEvent>? ExplorerMoved;
    public event Action<ExplorerConvertedToCampEvent>? ExplorerConvertedToCamp;
    public event Action<ProgressAdvancedEvent>? ProgressAdvanced;
    public event Action<WinnerCheckedEvent>? WinnerChecked;
    public event Action<AchievementUnlockedEvent>? AchievementUnlocked;
    public event Action<PlayerReconnectedEvent>? PlayerReconnected;
    public event Action<RoomConnectionState, string?>? RoomConnectionChanged;
    public event Action<InitialPlacementSubmittedEvent>? InitialPlacementSubmitted;
    public event Action<LobbyInviteDto, CancellationToken>? LobbyInviteReceived;
    public event Action<FriendRequestDto, CancellationToken>? FriendRequestReceived;


    public GameClient(
        string baseUrl, ILogger<GameClient> logger, HttpClient? httpClient = null)
    {
        _baseUrl = baseUrl.TrimEnd('/');
        _httpClient = httpClient ?? new HttpClient();
        _logger = logger;
        AccountToken = _accountRequests.Token;
    }

    public async Task<(bool Ok, string? Error)> CreateSessionAsync(MapType mapType = MapType.Classic, int? seed = null)
    {
        try
        {
            await EnsureConnectedAsync();

            var code = await _hub!.InvokeAsync<string>("CreateSessionWithMap", mapType, seed);
            GameCode = code;
            _hasJoinedSession = false;
            return (true, null);
        }
        catch (Exception ex)
        {
            return Fail(ex);
        }
    }

    public Task<(bool Ok, string? Error)> StartGameAsync() =>
        InvokeGameMethodAsync("StartGame", false);

    public async Task<(bool Ok, string? Error)> AddBotAsync(bool useModel = false)
    {
        if (!_hasJoinedSession ||
            string.IsNullOrWhiteSpace(GameCode) ||
            string.IsNullOrWhiteSpace(_accessToken))
            return (false, "Сначала создайте комнату и подключитесь к ней.");

        try
        {
            var kind = useModel ? "?kind=ai" : "";
            using var request = new HttpRequestMessage(HttpMethod.Post,
                $"{_baseUrl}/api/sessions/{Uri.EscapeDataString(GameCode)}/bots{kind}");

            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", _accessToken);

            using var response = await _httpClient.SendAsync(request);
            if (response.IsSuccessStatusCode)
                return (true, null);

            var body = await response.Content.ReadAsStringAsync();
            var error = response.StatusCode switch
            {
                System.Net.HttpStatusCode.Unauthorized => "Сервер не подтвердил авторизацию. Переподключитесь к комнате.",
                System.Net.HttpStatusCode.Forbidden => "Добавить бота может только участник комнаты.",
                System.Net.HttpStatusCode.NotFound => "Комната или API ботов не найдены. Проверьте, что сервер обновлён.",
                System.Net.HttpStatusCode.Conflict when body.Contains("full", StringComparison.OrdinalIgnoreCase) => "В комнате нет свободных мест.",
                System.Net.HttpStatusCode.Conflict => "Нельзя добавить бота после начала игры.",
                _ => "Сервер не смог добавить бота. Попробуйте ещё раз."
            };
            return (false, error);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to add bot");
            return (false, "Не удалось связаться с сервером при добавлении бота.");
        }
    }

    public async Task<(bool Ok, string? Error)> AuthenticateGuestAsync(string username, CancellationToken token = default)
    {
        await _authenticationGate.WaitAsync(token);
        try
        {
            if (!string.IsNullOrWhiteSpace(_accessToken))
                return (true, null);
            for (int attempt = 0; attempt < 4; attempt++)
            {
                string guestName = attempt == 0
                    ? username
                    : $"{username}-{Guid.NewGuid():N}";
                string password = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32));
                using var response = await Http.PostAsJsonAsync(
                    $"{_baseUrl}/api/auth/register",
                    new { Username = guestName, Password = password }, token);
                string responseBody = await response.Content.ReadAsStringAsync(token);

                if (!response.IsSuccessStatusCode)
                {
                    if (responseBody.Contains("Username already exists", StringComparison.OrdinalIgnoreCase))
                        continue;

                    _logger.LogWarning("Guest registration failed with status {StatusCode}", response.StatusCode);
                    return (false, "Сервер не смог создать гостевого игрока.");
                }

                _accessToken = ParseAccessToken(responseBody);
                if (string.IsNullOrWhiteSpace(_accessToken))
                    return (false, "Сервер не подтвердил вход.");

                AuthenticatedUsername = guestName;
                return (true, null);
            }

            return (false, "Не удалось подобрать свободное имя гостя. Попробуйте ещё раз.");
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to register guest user");
            return (false, ex is HttpRequestException ? "Не удалось связаться с сервером." : "Не удалось войти в игру.");
        }
        finally
        {
            _authenticationGate.Release();
        }
    }

    public Task<(bool Ok, string? Error)> RegisterAccountAsync(string username, string password) =>
        AuthenticateAccountAsync(username, password, register: true);

    public Task<(bool Ok, string? Error)> SignInAsync(string username, string password) =>
        AuthenticateAccountAsync(username, password, register: false);

    private async Task<(bool Ok, string? Error)> AuthenticateAccountAsync(string username, string password, bool register)
    {
        username = username.Trim();
        if (username.Length == 0 || password.Length == 0)
            return (false, "Введите логин и пароль.");

        await _authenticationGate.WaitAsync();
        try
        {
            if (_hasJoinedSession)
                return (false, "Сначала покиньте комнату.");

            string action = register ? "register" : "login";
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
            using var response = await Http.PostAsJsonAsync($"{_baseUrl}/api/auth/{action}",
                new { Username = username, Password = password }, timeout.Token);
            string body = await response.Content.ReadAsStringAsync(timeout.Token);
            if (!response.IsSuccessStatusCode)
            {
                if (register && (response.StatusCode == HttpStatusCode.Conflict ||
                    response.StatusCode == HttpStatusCode.BadRequest &&
                    body.Contains("Username already exists", StringComparison.OrdinalIgnoreCase)))
                    return (false, "Этот логин уже занят.");
                if (!register && response.StatusCode == HttpStatusCode.Unauthorized)
                    return (false, "Неверный логин или пароль.");
                return (false, register ? "Сервер не смог создать аккаунт." : "Сервер не подтвердил вход.");
            }

            string? accessToken = ParseAccessToken(body);
            if (string.IsNullOrWhiteSpace(accessToken))
                return (false, "Сервер не подтвердил вход.");

            // An existing hub connection keeps the identity it authenticated with.
            RenewAccountToken();
            await DisconnectAsync();
            _accessToken = accessToken;
            AuthenticatedUsername = username;
            IsSignedInToAccount = true;
            return (true, null);
        }
        catch (OperationCanceledException)
        {
            return (false, "Сервер не ответил вовремя. Попробуйте ещё раз.");
        }
        catch (HttpRequestException)
        {
            return (false, "Не удалось связаться с сервером.");
        }
        catch (JsonException)
        {
            return (false, "Сервер вернул неверный ответ.");
        }
        finally
        {
            _authenticationGate.Release();
        }
    }

    public async Task<(bool Ok, string? Error)> SignOutAsync()
    {
        await _authenticationGate.WaitAsync();
        try
        {
            if (_hasJoinedSession)
                return (false, "Сначала покиньте комнату.");

            RenewAccountToken();
            await DisconnectAsync();
            _accessToken = null;
            AuthenticatedUsername = null;
            IsSignedInToAccount = false;
            return (true, null);
        }
        finally
        {
            _authenticationGate.Release();
        }
    }

    private void RenewAccountToken()
    {
        _accountRequests.Cancel();
        _accountRequests.Dispose();
        _accountRequests = new CancellationTokenSource();
        AccountToken = _accountRequests.Token;
    }

    private static string? ParseAccessToken(string body)
    {
        string value = body.Trim();
        return value.StartsWith('"') ? JsonSerializer.Deserialize<string>(value) : value;
    }

    // Локальный сервер не должен ходить через системный прокси.
    private static readonly HttpClient Http = new(new HttpClientHandler { UseProxy = false });

    public async Task<IReadOnlyList<RoomListing>> GetRoomsAsync(CancellationToken cancellationToken)
    {
        using var request = RoomRequest("api/sessions");
        using var response = await Http.SendAsync(request, cancellationToken);
        response.EnsureSuccessStatusCode();
        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync(cancellationToken));
        if (document.RootElement.ValueKind != JsonValueKind.Object)
            throw new JsonException("Expected a dictionary of sessions.");

        var listedRooms = document.RootElement.EnumerateObject()
            .Where(room => room.Name.Length == SessionCodeInput.CodeLength && room.Name.All(char.IsAsciiHexDigit))
            .OrderBy(room => room.Name, StringComparer.Ordinal)
            .ToArray();
        var rooms = new RoomListing?[listedRooms.Length];
        await Parallel.ForEachAsync(Enumerable.Range(0, listedRooms.Length),
            new ParallelOptions { CancellationToken = cancellationToken, MaxDegreeOfParallelism = 6 },
            async (index, token) =>
            {
                var room = listedRooms[index];
                var code = room.Name;
                string? name = room.Value.ValueKind == JsonValueKind.Object &&
                    room.Value.TryGetProperty("name", out var value) && value.ValueKind == JsonValueKind.String
                    ? value.GetString() : null;
                using var playersRequest = RoomRequest($"api/sessions/{code}/players");
                using var players = await Http.SendAsync(playersRequest, token);
                if (players.StatusCode == System.Net.HttpStatusCode.NotFound) return;
                players.EnsureSuccessStatusCode();
                var snapshot = GameSnapshotParser.ParsePlayers(
                    await players.Content.ReadAsStringAsync(token), null, null);
                if (snapshot.Players.Count > 0 && snapshot.Players.All(player =>
                        player.Camps.Count == 0 && player.Explorers.Count == 0))
                    rooms[index] = new RoomListing(code, snapshot.Players.Count, name);
            });
        return rooms.OfType<RoomListing>().ToArray();
    }

    public async Task<bool> SetRoomNameAsync(string name)
    {
        if (GameCode is not { } code || string.IsNullOrWhiteSpace(_accessToken)) return false;
        using var request = new HttpRequestMessage(HttpMethod.Post, $"{_baseUrl}/api/sessions/{code}/name");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", _accessToken);
        request.Content = JsonContent.Create(name);
        try
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
            using var response = await Http.SendAsync(request, timeout.Token);
            return response.IsSuccessStatusCode;
        }
        catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException)
        {
            _logger.LogWarning(ex, "Failed to set the name of room {Code}", code);
            return false;
        }
    }

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true
    };

    public async Task<IReadOnlyList<AchievementUnlockedEvent>> GetMyAchievementsAsync(CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(_accessToken))
            throw new InvalidOperationException("Authenticate before requesting achievements.");

        using var request = RoomRequest("api/achievements/me");
        using var response = await Http.SendAsync(request, cancellationToken);
        response.EnsureSuccessStatusCode();
        string json = await response.Content.ReadAsStringAsync(cancellationToken);
        return JsonSerializer.Deserialize<List<AchievementUnlockedEvent>>(json, JsonOptions)
            ?? new List<AchievementUnlockedEvent>();
    }

    public async Task<IReadOnlyList<LeaderboardEntry>> GetLeaderboardAsync(int limit = 50, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(_accessToken))
            throw new InvalidOperationException("Authenticate before requesting leaderboard.");

        int clampedLimit = Math.Clamp(limit, 1, 200);
        using var request = RoomRequest($"api/leaderboard/{clampedLimit}");
        using var response = await Http.SendAsync(request, cancellationToken);
        response.EnsureSuccessStatusCode();
        string json = await response.Content.ReadAsStringAsync(cancellationToken);
        return JsonSerializer.Deserialize<List<LeaderboardEntry>>(json, JsonOptions)
            ?? new List<LeaderboardEntry>();
    }

    private HttpRequestMessage RoomRequest(string path)
    {
        var request = new HttpRequestMessage(HttpMethod.Get, $"{_baseUrl}/{path}");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", _accessToken);
        return request;
    }

    /// <summary>
    /// Забирает состояние игроков сессии по уже существующему REST-эндпоинту
    /// GET /api/sessions/{code}/players. null — если забрать не удалось.
    /// </summary>
    public async Task<GameSnapshot?> GetSnapshotAsync()
    {
        if (GameCode is not { } code || string.IsNullOrWhiteSpace(code))
            return null;

        try
        {
            if (string.IsNullOrWhiteSpace(_accessToken))
                return null;

            using var request = new HttpRequestMessage(HttpMethod.Get, $"{_baseUrl}/api/sessions/{code}/players?snapshot=true&includeExploration=true");
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", _accessToken);
            using var response = await Http.SendAsync(request);
            response.EnsureSuccessStatusCode();
            string json = await response.Content.ReadAsStringAsync();
            using var document = JsonDocument.Parse(json);
            var root = document.RootElement;
            var players = root.ValueKind switch
            {
                JsonValueKind.Array => root,
                JsonValueKind.Object => root.GetProperty("players"),
                _ => throw new JsonException("Expected a player array or a session snapshot object.")
            };
            var snapshot = GameSnapshotParser.ParsePlayers(players.GetRawText(), null, null);
            if (root.ValueKind == JsonValueKind.Object)
            {
                if (root.TryGetProperty("winnerPlayerId", out var winnerId) && winnerId.ValueKind == JsonValueKind.String && winnerId.TryGetGuid(out var parsedWinner))
                    snapshot.WinnerPlayerId = parsedWinner;
                if (root.TryGetProperty("roomName", out var roomName) && roomName.ValueKind == JsonValueKind.String)
                    snapshot.RoomName = roomName.GetString();
                if (root.TryGetProperty("setup", out var setup) && setup.ValueKind == JsonValueKind.Object)
                    snapshot.Setup = setup.Deserialize<SetupSnapshot>(new JsonSerializerOptions(JsonSerializerDefaults.Web));
                if (root.TryGetProperty("exploration", out var exploration))
                    snapshot.Exploration = exploration.Deserialize<ExplorationSnapshot>(new JsonSerializerOptions(JsonSerializerDefaults.Web));
            }
            await Task.WhenAll(snapshot.Players.Where(player => player.VictoryPoints == null)
                .Select(player => ReadVictoryPointsAsync(code, player)));
            return snapshot;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to fetch session players");
            return null;
        }
    }

    private async Task ReadVictoryPointsAsync(string code, PlayerSnapshot player)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(2));
        try
        {
            using var request = RoomRequest($"api/sessions/{code}/players/{player.Id}/victory-points");
            using var response = await Http.SendAsync(request, timeout.Token);
            if (response.IsSuccessStatusCode)
                player.VictoryPoints = await response.Content.ReadFromJsonAsync<int?>(timeout.Token);
        }
        catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException or JsonException)
        {
            _logger.LogDebug(ex, "Failed to read victory points for room {Code}", code);
        }
    }

    public async Task<(bool IsSuccess, string? Error)> ConnectAsync(string gameCode, string username = "Player")
    {
        if (string.IsNullOrWhiteSpace(gameCode))
        {
            return (false, "Введите код комнаты.");
        }

        string code = gameCode.Trim().ToUpperInvariant();
        if (_hasJoinedSession)
        {
            if (GameCode == code) return await ReconnectAsync(code);
            return (false, "Сначала покиньте текущую комнату.");
        }

        try
        {
            var auth = await AuthenticateGuestAsync(username);
            if (!auth.Ok)
                return (false, auth.Error);

            await EnsureConnectedAsync();

            var players = await _hub!.InvokeAsync<int>("JoinSession", code);

            GameCode = code;
            PlayerCount = players;
            _hasJoinedSession = true;
            DisplayBoard = (await _hub!.InvokeAsync<BoardLayout>("GetBoardLayout", code)).ToDisplayBoard();
            return (true, null);
        }
        catch (Exception ex)
        {
            return Fail(ex);
        }
    }

    // Совместимость с UI клиента: создание сессии возвращает её код в Data.
    public async Task<(bool IsSuccess, string? Data)> CreateAsync()
    {
        var result = await CreateSessionAsync();
        return (result.Ok, result.Ok ? GameCode : result.Error);
    }

    public Task<(bool Ok, string? Error)> LeaveSessionAsync() =>
        InvokeGameMethodAsync("LeaveSession", true);

    public Task<(bool Ok, string? Error)> RollPhaseAsync(Guid playerId) =>
        InvokeGameMethodAsync("RollPhase", false, playerId);

    public Task<(bool Ok, string? Error)> DiscardResourcesDecisionAsync(
        Dictionary<ResourceType, int> selectedResources) =>
        InvokeGameMethodAsync("DiscardResourcesDecision", false, selectedResources);

    public Task<(bool Ok, string? Error)> SubmitTradeDecisionAsync(
        Guid playerId, Guid tradeId, bool isAccepted) =>
        InvokeGameMethodAsync("SubmitTradeDecision", false, playerId, tradeId, isAccepted);

    public Task<(bool Ok, string? Error)> TradeWithPlayerAsync(
        Guid targetPlayerId, Dictionary<ResourceType, int> offer, Dictionary<ResourceType, int> request) =>
        InvokeGameMethodAsync("TradeWithPlayer", false, targetPlayerId, offer, request);

    public Task<(bool Ok, string? Error)> TradeWithBankAsync(
        Dictionary<ResourceType, int> resourcesToGive,
        ResourceType resourceToGet) =>
        InvokeGameMethodAsync("TradeWithBank", false, resourcesToGive, resourceToGet);

    public Task<(bool Ok, string? Error)> ConvertExplorerToCampAsync(AxialCoords nodeCoords) =>
        InvokeGameMethodAsync("ConvertExplorerToCamp", false, nodeCoords);

    public Task<(bool Ok, string? Error)> CreateExplorerAsync(AxialCoords nodeCoords) =>
        InvokeGameMethodAsync("CreateExplorer", false, nodeCoords);

    public Task<(bool Ok, string? Error)> ResolveExplorationAsync(ExplorationChoice choice, object? value)
    {
        string method = choice.Kind switch
        {
            nameof(ChooseEnemyDecision) => "SubmitChooseEnemy",
            nameof(ChooseEnemyDestinationDecision) => "SubmitChooseEnemyDestination",
            nameof(ChooseStealTargetDecision) => "SubmitChooseStealTarget",
            nameof(ChooseDesertificationHexDecision) => "SubmitChooseDesertificationHex",
            _ => throw new ArgumentException("Unknown exploration decision.")
        };
        return InvokeGameMethodAsync(method, false, choice.Id, value!);
    }

    public Task<(bool Ok, string? Error)> MoveExplorerAsync(List<AxialCoords> route) =>
        InvokeGameMethodAsync("MoveExplorer", false, route);

    public Task<(bool Ok, string? Error)> AdvanceProgressAsync(ProgressType progressType) =>
        InvokeGameMethodAsync("AdvanceProgress", false, progressType);

    public Task<(bool Ok, string? Error)> CheckWinnerAsync() =>
        InvokeGameMethodAsync("CheckWinner", false);

    public Task<(bool Ok, string? Error)> EndTurnAsync() =>
        InvokeGameMethodAsync("EndTurn", false);

    public Task<(bool Ok, string? Error)> RollSetupDiceAsync() =>
        InvokeGameMethodAsync("RollSetupDice", false);

    public Task<(bool Ok, string? Error)> SubmitInitialPlacementAsync(AxialCoords nodeCoords) =>
        InvokeGameMethodAsync("SubmitInitialPlacement", false, nodeCoords);

    public async Task<(bool Ok, string? Error)> ReconnectAsync(string gameCode)
    {
        string code = gameCode.Trim().ToUpperInvariant();
        if (!_hasJoinedSession || GameCode != code)
            return (false, "Нет игровой сессии для переподключения.");
        if (_roomConnection == RoomConnectionState.Reconnecting)
            return (false, "Переподключение уже выполняется.");

        SetRoomConnection(RoomConnectionState.Reconnecting);
        try
        {
            await EnsureConnectedAsync();
            return await RestoreRoomAsync(_hub!, code);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Failed to reconnect to room {Code}", code);
            const string error = "Не удалось восстановить связь с сервером.";
            if (_hasJoinedSession && GameCode == code)
                SetRoomConnection(RoomConnectionState.ReconnectRequired, error);
            return (false, error);
        }
    }

    private async Task<(bool Ok, string? Error)> RestoreRoomAsync(HubConnection connection, string code)
    {
        if (_hub != connection || !_hasJoinedSession || GameCode != code)
            return (false, "Вы уже покинули комнату.");

        try
        {
            await connection.InvokeAsync("ReconnectToSession", code);
            var board = DisplayBoard ?? (await connection.InvokeAsync<BoardLayout>("GetBoardLayout", code)).ToDisplayBoard();
            if (_hub != connection || !_hasJoinedSession || GameCode != code)
                return (false, "Вы уже покинули комнату.");

            DisplayBoard = board;
            SetRoomConnection(RoomConnectionState.Connected);
            return (true, null);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Failed to restore membership in room {Code}", code);
            string error = ex is HubException
                ? TranslateServerError(ex.Message) ?? "Сервер не смог восстановить игрока в комнате."
                : "Не удалось восстановить связь с комнатой.";
            if (_hub == connection && _hasJoinedSession && GameCode == code)
                SetRoomConnection(RoomConnectionState.ReconnectRequired, error);
            return (false, error);
        }
    }

    private void SetRoomConnection(RoomConnectionState state, string? error = null)
    {
        _roomConnection = state;
        RoomConnectionChanged?.Invoke(state, error);
    }

    public async Task DisconnectAsync()
    {
        var connection = _hub;
        _hub = null;
        var code = _hasJoinedSession ? GameCode : null;
        ClearSession();
        if (connection is null) return;

        try
        {
            if (code is not null && connection.State == HubConnectionState.Connected)
                await connection.InvokeAsync("LeaveSession", code);
            await connection.StopAsync();
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Error occurred while disconnecting from the hub.");
        }
        finally
        {
            await connection.DisposeAsync();
        }
    }

    private async Task EnsureConnectedAsync()
    {
        if (_hub?.State == HubConnectionState.Connected)
            return;
        if (_hub?.State is HubConnectionState.Connecting or HubConnectionState.Reconnecting)
            throw new InvalidOperationException("The hub is already connecting.");

        if (string.IsNullOrWhiteSpace(_accessToken))
            throw new InvalidOperationException("Authenticate the guest user before connecting to SignalR.");

        if (_hub is { } oldConnection)
        {
            _hub = null;
            await oldConnection.DisposeAsync();
        }

        var hubUrl = _baseUrl.EndsWith("/gamehub", StringComparison.OrdinalIgnoreCase)
            ? _baseUrl
            : $"{_baseUrl}/gamehub";

        var connection = new HubConnectionBuilder()
            .WithUrl(hubUrl, options =>
            {
                options.AccessTokenProvider = () => Task.FromResult<string?>(_accessToken);
                options.HttpMessageHandlerFactory = handler =>
                {
                    if (handler is HttpClientHandler httpClientHandler)
                        httpClientHandler.UseProxy = false;
                    return handler;
                };
            })
            .WithAutomaticReconnect()
            .Build();
        _hub = connection;
        connection.Reconnecting += _ =>
        {
            if (_hub == connection && _hasJoinedSession)
                SetRoomConnection(RoomConnectionState.Reconnecting);
            return Task.CompletedTask;
        };
        connection.Reconnected += async _ =>
        {
            if (_hub == connection && _hasJoinedSession && GameCode is { } code)
                await RestoreRoomAsync(connection, code);
        };
        connection.Closed += _ =>
        {
            if (_hub == connection && _hasJoinedSession)
                SetRoomConnection(RoomConnectionState.ReconnectRequired, "Связь с комнатой потеряна.");
            return Task.CompletedTask;
        };

        _hub.On("RoomNameChanged", () => RoomNameChanged?.Invoke());
        _hub.On<JsonElement>("PlayerCountChanged", payload =>
        {
            if (payload.ValueKind == JsonValueKind.Array)
            {
                var players = payload.Deserialize<List<PlayerDto>>() ?? new List<PlayerDto>();
                PlayerCount = players.Count;
                PlayerListChanged?.Invoke(players);
            }
            else if (payload.ValueKind == JsonValueKind.Number && payload.TryGetInt32(out var count))
            {
                PlayerCount = count;
            }
            else
            {
                _logger.LogWarning("Received an unsupported PlayerCountChanged payload.");
                return;
            }
            PlayerCountChanged?.Invoke(PlayerCount);
        });
        _hub.On<JsonElement>("SetupDiceRolled", _ => SetupDiceRolled?.Invoke());
        _hub.On<GameStartedEvent>("GameStarted", value => GameStarted?.Invoke(value));
        _hub.On<TurnChangedEvent>("TurnChanged", value => TurnChanged?.Invoke(value));
        _hub.On<SevenRolledEvent>("SevenRolled", value => SevenRolled?.Invoke(value));
        _hub.On<DiscardResourcesSubmittedEvent>(
            "DiscardResourcesSubmitted",
            value => DiscardResourcesSubmitted?.Invoke(value));
        _hub.On<TradeDecisionSubmittedEvent>(
            "TradeDecisionSubmitted",
            value => TradeDecisionSubmitted?.Invoke(value));
        _hub.On<RollPhaseCompletedEvent>("RollPhaseCompleted", value => RollPhaseCompleted?.Invoke(value));
        _hub.On<PlayerTradeRequestedEvent>(
            "PlayerTradeRequested",
            value => PlayerTradeRequested?.Invoke(value));
        _hub.On<BankTradeCompletedEvent>("BankTradeCompleted", value => BankTradeCompleted?.Invoke(value));
        _hub.On<ExplorerCreatedEvent>("ExplorerCreated", value => ExplorerCreated?.Invoke(value));
        _hub.On<JsonElement>("DesicionRequired", _ => ExplorationChanged?.Invoke());
        _hub.On<Guid>("ExplorationChanged", _ => ExplorationChanged?.Invoke());
        _hub.On<ExplorerMovedEvent>("ExplorerMoved", value => ExplorerMoved?.Invoke(value));
        _hub.On<ExplorerConvertedToCampEvent>(
            "ExplorerConvertedToCamp",
            value => ExplorerConvertedToCamp?.Invoke(value));
        _hub.On<ProgressAdvancedEvent>("ProgressAdvanced", value => ProgressAdvanced?.Invoke(value));
        _hub.On<WinnerCheckedEvent>("WinnerChecked", value => WinnerChecked?.Invoke(value));
        _hub.On<AchievementUnlockedEvent>(
            "AchievementUnlocked",
            value => AchievementUnlocked?.Invoke(value));
        _hub.On<Guid>("PlayerReconnected", id => PlayerReconnected?.Invoke(new PlayerReconnectedEvent(id)));

        _hub.On<InitialPlacementSubmittedEvent>(
            "InitialPlacementSubmitted",
            value => InitialPlacementSubmitted?.Invoke(value));
        var account = AccountToken;
        connection.On<LobbyInviteDto>("LobbyInviteReceived",
            value => LobbyInviteReceived?.Invoke(value, account));
        connection.On<FriendRequestDto>("FriendRequestReceived",
            value => FriendRequestReceived?.Invoke(value, account));

        
        await connection.StartAsync();
    }

    private async Task<(bool Ok, string? Error)> InvokeGameMethodAsync(
        string methodName,
        bool clearSessionOnSuccess,
        params object[] args)
    {
        var code = GameCode;
        if (string.IsNullOrWhiteSpace(code))
        {
            return (false, "Вы не подключены к игре.");
        }
        if (_roomConnection != RoomConnectionState.Connected ||
            _hub is not { State: HubConnectionState.Connected } connection)
            return (false, "Дождитесь переподключения к комнате.");

        try
        {
            var invocationArgs = new object[args.Length + 1];
            invocationArgs[0] = code;
            Array.Copy(args, 0, invocationArgs, 1, args.Length);

            // Вызываем через перегрузки InvokeAsync с позиционными аргументами:
            // InvokeAsync(method, argsArray) принял бы массив за один аргумент,
            // а InvokeCoreAsync с typeof(void) падает на разборе пустого ответа.
            await InvokeHubMethodAsync(connection, methodName, invocationArgs);

            if (clearSessionOnSuccess)
                ClearSession();

            return (true, null);
        }
        catch (HubException ex)
        {
            // Сервер отклонил действие (неверная фаза, не тот игрок) — сессию не теряем.
            _logger.LogWarning(ex, "Hub rejected {Method}", methodName);
            return (false, TranslateServerError(ex.Message));
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Failed to send {Method} to room {Code}", methodName, code);
            return (false, "Не удалось отправить действие в комнату.");
        }
    }

    private static Task InvokeHubMethodAsync(HubConnection connection, string methodName, object?[] args) => args.Length switch
    {
        1 => connection.InvokeAsync(methodName, args[0]),
        2 => connection.InvokeAsync(methodName, args[0], args[1]),
        3 => connection.InvokeAsync(methodName, args[0], args[1], args[2]),
        4 => connection.InvokeAsync(methodName, args[0], args[1], args[2], args[3]),
        _ => throw new InvalidOperationException(
            $"Unsupported argument count {args.Length} for hub method {methodName}."),
    };

    public async Task AuthenticateForDevelopmentAsync()
    {
        await _authenticationGate.WaitAsync();
        try
        {
            if (!string.IsNullOrWhiteSpace(_accessToken)) return;
            using var response = await _httpClient.PostAsJsonAsync(
                $"{_baseUrl}/api/auth/dev/login", new { username = "dev", password = "" });
            response.EnsureSuccessStatusCode();
            var token = ParseAccessToken(await response.Content.ReadAsStringAsync());
            if (string.IsNullOrWhiteSpace(token))
                throw new InvalidOperationException("Development login returned an empty token.");
            _accessToken = token;
            AuthenticatedUsername = "dev";
        }
        finally
        {
            _authenticationGate.Release();
        }
    }

    private (bool Ok, string? Error) Fail(Exception ex)
    {
        ClearSession();
        _logger.LogError(ex, "Error occurred in the client");

        var message = ex switch
        {
            HubException => TranslateServerError(ex.Message),
            HttpRequestException => "Не удалось связаться с сервером.",
            _ => null,
        };

        return (false, message);
    }

    private static string? TranslateServerError(string message)
    {
        // SignalR can prepend the hub method name to the server's error text.
        if (message.Contains("SessionId doesn`t exist", StringComparison.OrdinalIgnoreCase) ||
            message.Contains("Session not found", StringComparison.OrdinalIgnoreCase))
            return "Комната не найдена. Проверьте код.";
        if (message.Contains("Player not found in this session", StringComparison.OrdinalIgnoreCase))
            return "Ваше место в комнате больше недоступно.";
        if (message.Contains("No available colors", StringComparison.OrdinalIgnoreCase))
            return "В комнате нет свободных мест.";
        if (message.Contains("Player already exists", StringComparison.OrdinalIgnoreCase))
            return "Вы уже в этой комнате.";
        if (message.Contains("Failed to start game", StringComparison.OrdinalIgnoreCase))
            return "Не удалось начать игру. Проверьте, что в комнате есть хотя бы три игрока.";
        if (message.Contains("It is not your turn", StringComparison.OrdinalIgnoreCase) ||
            message.Contains("'s turn.", StringComparison.OrdinalIgnoreCase))
            return "Сейчас ход другого игрока.";
        if (message.Contains("pending decisions to resolve", StringComparison.OrdinalIgnoreCase))
            return "Сначала завершите незаконченные действия.";
        if (message.Contains("not enough resources", StringComparison.OrdinalIgnoreCase) ||
            message.Contains("cannot afford", StringComparison.OrdinalIgnoreCase))
            return "Недостаточно ресурсов.";

        return null;
    }

    private async Task<HubConnection> GetSocialConnectionAsync(CancellationToken account)
    {
        await _authenticationGate.WaitAsync(account);
        try
        {
            account.ThrowIfCancellationRequested();
            await EnsureConnectedAsync();
            return _hub!;
        }
        finally
        {
            _authenticationGate.Release();
        }
    }

    public async Task<(bool Ok, string? Error, List<UserSearchResultDto>? Value)> SearchUsersAsync(string query, CancellationToken account)
    {
        try
        {
            var connection = await GetSocialConnectionAsync(account);
            var results = await connection.InvokeAsync<List<UserSearchResultDto>>("SearchUsers", query, account);
            return (true, null, results);
        }
        catch (HubException ex) { return (false, ex.Message, null); }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "SearchUsers failed");
            return (false, "Не удалось подключиться к серверу. Войдите в аккаунт.", null);
        }
    }

    public async Task<(bool Ok, string? Error)> SendFriendRequestAsync(Guid targetUserId, CancellationToken account)
    {
        try
        {
            var connection = await GetSocialConnectionAsync(account);
            await connection.InvokeAsync("SendFriendRequest", targetUserId, account);
            return (true, null);
        }
        catch (HubException ex) { return (false, ex.Message); }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "SendFriendRequest failed");
            return (false, "Не удалось подключиться к серверу. Войдите в аккаунт.");
        }
    }

    public async Task<(bool Ok, string? Error, List<FriendDto>? Value)> GetFriendsAsync(CancellationToken account)
    {
        try
        {
            var connection = await GetSocialConnectionAsync(account);
            var friends = await connection.InvokeAsync<List<FriendDto>>("GetFriends", account);
            return (true, null, friends);
        }
        catch (HubException ex) { return (false, ex.Message, null); }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "GetFriends failed");
            return (false, "Не удалось подключиться к серверу. Войдите в аккаунт.", null);
        }
    }
    
    public async Task<(bool Ok, string? Error, List<FriendRequestDto>? Value)> GetFriendRequestsAsync(CancellationToken account)
    {
        try
        {
            var connection = await GetSocialConnectionAsync(account);
            var list = await connection.InvokeAsync<List<FriendRequestDto>>("GetFriendRequests", account);
            return (true, null, list);
        }
        catch (HubException ex) { return (false, ex.Message, null); }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "GetFriendRequests failed");
            return (false, "Не удалось подключиться к серверу. Войдите в аккаунт.", null);
        }
    }

    public async Task<(bool Ok, string? Error)> AcceptFriendRequestAsync(Guid requestId, CancellationToken account)
    {
        try
        {
            var connection = await GetSocialConnectionAsync(account);
            await connection.InvokeAsync("AcceptFriendRequest", requestId, account);
            return (true, null);
        }
        catch (HubException ex) { return (false, ex.Message); }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "AcceptFriendRequest failed");
            return (false, "Не удалось подключиться к серверу.");
        }
    }

    public async Task<(bool Ok, string? Error)> DeclineFriendRequestAsync(Guid requestId, CancellationToken account)
    {
        try
        {
            var connection = await GetSocialConnectionAsync(account);
            await connection.InvokeAsync("DeclineFriendRequest", requestId, account);
            return (true, null);
        }
        catch (HubException ex) { return (false, ex.Message); }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "DeclineFriendRequest failed");
            return (false, "Не удалось подключиться к серверу.");
        }
    }
    
    
    public async Task<(bool Ok, string? Error)> InviteFriendAsync(string lobbyCode, Guid friendId, CancellationToken account)
    {
        try
        {
            var connection = await GetSocialConnectionAsync(account);
            await connection.InvokeAsync("InviteFriend", lobbyCode, friendId, account);
            return (true, null);
        }
        catch (HubException ex) { return (false, ex.Message); }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "InviteFriend failed");
            return (false, "Не удалось подключиться к серверу. Войдите в аккаунт.");
        }
    }
    
    private void ClearSession()
    {
        DisplayBoard = null;
        GameCode = null;
        PlayerCount = 0;
        _hasJoinedSession = false;
        _roomConnection = RoomConnectionState.Connected;
    }

    public async ValueTask DisposeAsync() => await DisconnectAsync();
}

public sealed record PlayerDto(Guid Id, string Name);
public sealed record GameStartedEvent(Guid? CurrentPlayerId, TurnPhase CurrentPhase);
public sealed record SetupDiceRolledEvent(
    Guid PlayerId,
    int DiceRoll,
    bool OrderFinalized,
    Guid[] PlayersToRollNext,
    Guid[] SetupPlayerOrder);
public sealed record TurnChangedEvent(Guid NextPlayerId, string NextPlayerUsername);
public sealed record RollPhaseCompletedEvent(Guid PlayerId, int DiceRoll, ResourceProduction? Production = null);
public sealed record PlayerTradeRequestedEvent(
    Guid Source,
    Guid Target,
    Dictionary<ResourceType, int> Offer,
    Dictionary<ResourceType, int> Request,
    Guid TradeId);

public sealed record BankTradeCompletedEvent(
    Guid PlayerId,
    Dictionary<ResourceType, int> Given,
    Dictionary<ResourceType, int> Received);

public sealed record ExplorerCreatedEvent(Guid Id, AxialCoords NodeCoords);
public sealed record ExplorerMovedEvent(Guid Id, List<AxialCoords> Route);
public sealed record ExplorerConvertedToCampEvent(Guid Id, AxialCoords NodeCoords);
public sealed record ProgressAdvancedEvent(Guid Id, ProgressType ProgressType);
public sealed record WinnerCheckedEvent(Guid Id);
public sealed record AchievementUnlockedEvent(
    string Username,
    string Code,
    string Title,
    string Description,
    int TargetCount,
    int CurrentCount,
    bool IsUnlocked,
    DateTime? UnlockedAt);
public sealed record LeaderboardEntry(
    string Username,
    int TotalGames,
    int Wins,
    int Losses,
    int CurrentWinStreak,
    int FriendsAdded);
public sealed record SevenRolledEvent(Guid PlayerId, int DiceRoll, List<PendingDecisionEvent> PendingDecisions);
public sealed record PendingDecisionEvent(Guid PlayerId, string DecisionType, int RequiredCount);
public sealed record DiscardResourcesSubmittedEvent(Guid PlayerId);
public sealed record TradeDecisionSubmittedEvent(
    Guid SourcePlayerId,
    Guid TargetPlayerId,
    Guid TradeId,
    bool IsAccepted);
public sealed record PlayerReconnectedEvent(Guid PlayerId);

public enum RoomConnectionState { Connected, Reconnecting, ReconnectRequired }
public sealed record InitialPlacementSubmittedEvent(
    Guid PlayerId,
    AxialCoords NodeCoords,
    Guid? NextPlayerId,
    GameStatus Status,
    TurnPhase Phase);
