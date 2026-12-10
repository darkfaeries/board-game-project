using Microsoft.AspNetCore.SignalR;
using Microsoft.AspNetCore.SignalR.Client;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text.Json;

namespace GameClient;

public class GameClient : IAsyncDisposable
{
    private readonly string _baseUrl;
    private readonly ILogger<GameClient> _logger;
    private HubConnection? _hub;
    private bool _hasJoinedSession;
    private readonly HttpClient _httpClient;
    private string? _accessToken;

    public string? GameCode { get; private set; }
    public string? AuthenticatedUsername { get; private set; }
    public int PlayerCount { get; private set; }
    public bool IsConnected => _hub?.State == HubConnectionState.Connected;

    public event Action<int>? PlayerCountChanged;
    public event Action<List<PlayerDto>>? PlayerListChanged;
    public event Action<GameStartedEvent>? GameStarted;
    public event Action<TurnChangedEvent>? TurnChanged;
    public event Action<SevenRolledEvent>? SevenRolled;
    public event Action<DiscardResourcesSubmittedEvent>? DiscardResourcesSubmitted;
    public event Action<TradeDecisionSubmittedEvent>? TradeDecisionSubmitted;
    public event Action<RollPhaseCompletedEvent>? RollPhaseCompleted;
    public event Action<PlayerTradeRequestedEvent>? PlayerTradeRequested;
    public event Action<BankTradeCompletedEvent>? BankTradeCompleted;
    public event Action<ExplorerCreatedEvent>? ExplorerCreated;
    public event Action<ExplorerMovedEvent>? ExplorerMoved;
    public event Action<ExplorerConvertedToCampEvent>? ExplorerConvertedToCamp;
    public event Action<ProgressAdvancedEvent>? ProgressAdvanced;
    public event Action<WinnerCheckedEvent>? WinnerChecked;
    public event Action<PlayerReconnectedEvent>? PlayerReconnected;
    public event Action<InitialPlacementSubmittedEvent>? InitialPlacementSubmitted;


    public GameClient(
        string baseUrl, ILogger<GameClient> logger, HttpClient? httpClient = null)
    {
        _baseUrl = baseUrl.TrimEnd('/');
        _httpClient = httpClient ?? new HttpClient();
        _logger = logger;
    }

    public async Task<(bool Ok, string? Error)> CreateSessionAsync()
    {
        try
        {
            await EnsureConnectedAsync();

            var code = await _hub!.InvokeAsync<string>("CreateSession");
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

    public async Task<(bool Ok, string? Error)> AddBotAsync()
    {
        if (!_hasJoinedSession ||
            string.IsNullOrWhiteSpace(GameCode) ||
            string.IsNullOrWhiteSpace(_accessToken))
            return (false, "Сначала создайте комнату и подключитесь к ней.");

        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Post,
                $"{_baseUrl}/api/sessions/{Uri.EscapeDataString(GameCode)}/bots");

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

    public async Task<(bool Ok, string? Error)> AuthenticateGuestAsync(string username)
    {
        if (!string.IsNullOrWhiteSpace(_accessToken))
            return (true, null);

        try
        {
            for (int attempt = 0; attempt < 4; attempt++)
            {
                string guestName = attempt == 0
                    ? username
                    : $"{username}-{Guid.NewGuid():N}";
                string password = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32));
                using var response = await Http.PostAsJsonAsync(
                    $"{_baseUrl}/api/auth/register",
                    new { Username = guestName, Password = password });
                string responseBody = await response.Content.ReadAsStringAsync();

                if (!response.IsSuccessStatusCode)
                {
                    if (responseBody.Contains("Username already exists", StringComparison.OrdinalIgnoreCase))
                        continue;

                    _logger.LogWarning("Guest registration failed with status {StatusCode}", response.StatusCode);
                    return (false, "Сервер не смог создать гостевого игрока.");
                }

                string tokenResponse = responseBody.Trim();
                _accessToken = tokenResponse.StartsWith('"')
                    ? JsonSerializer.Deserialize<string>(tokenResponse)
                    : tokenResponse;
                if (string.IsNullOrWhiteSpace(_accessToken))
                    return (false, "Сервер не подтвердил вход.");

                AuthenticatedUsername = guestName;
                return (true, null);
            }

            return (false, "Не удалось подобрать свободное имя гостя. Попробуйте ещё раз.");
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to register guest user");
            return (false, ex is HttpRequestException ? "Не удалось связаться с сервером." : "Не удалось войти в игру.");
        }
    }

    // Локальный сервер не должен ходить через системный прокси.
    private static readonly HttpClient Http = new(new HttpClientHandler { UseProxy = false });

    /// <summary>
    /// Забирает состояние игроков сессии по уже существующему REST-эндпоинту
    /// GET /api/sessions/{code}/players. null — если забрать не удалось.
    /// </summary>
    public async Task<GameSnapshot?> GetSnapshotAsync()
    {
        if (string.IsNullOrWhiteSpace(GameCode))
            return null;

        try
        {
            if (string.IsNullOrWhiteSpace(_accessToken))
                return null;

            using var request = new HttpRequestMessage(HttpMethod.Get, $"{_baseUrl}/api/sessions/{GameCode}/players");
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", _accessToken);
            using var response = await Http.SendAsync(request);
            response.EnsureSuccessStatusCode();
            string json = await response.Content.ReadAsStringAsync();
            return GameSnapshotParser.ParsePlayers(json, null, null);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to fetch session players");
            return null;
        }
    }

    public async Task<(bool IsSuccess, string? Error)> ConnectAsync(string gameCode, string username = "Player")
    {
        if (string.IsNullOrWhiteSpace(gameCode))
        {
            return (false, "Введите код комнаты.");
        }

        try
        {
            var auth = await AuthenticateGuestAsync(username);
            if (!auth.Ok)
                return (false, auth.Error);

            await EnsureConnectedAsync();

            var code = gameCode.Trim().ToUpperInvariant();
            var players = await _hub!.InvokeAsync<int>("JoinSession", code);

            GameCode = code;
            PlayerCount = players;
            _hasJoinedSession = true;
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

    public Task<(bool Ok, string? Error)> MoveExplorerAsync(List<AxialCoords> route) =>
        InvokeGameMethodAsync("MoveExplorer", false, route);

    public Task<(bool Ok, string? Error)> AdvanceProgressAsync(ProgressType progressType) =>
        InvokeGameMethodAsync("AdvanceProgress", false, progressType);

    public Task<(bool Ok, string? Error)> CheckWinnerAsync() =>
        InvokeGameMethodAsync("CheckWinner", false);

    public Task<(bool Ok, string? Error)> EndTurnAsync() =>
        InvokeGameMethodAsync("EndTurn", false);

    public Task<(bool Ok, string? Error)> SubmitInitialPlacementAsync(AxialCoords nodeCoords) =>
        InvokeGameMethodAsync("SubmitInitialPlacement", false, nodeCoords);

    public Task<(bool Ok, string? Error)> ReconnectAsync(string gameCode) =>
        InvokeGameMethodAsync("ReconnectToSession", false, gameCode);

    public async Task DisconnectAsync()
    {
        if (_hub is null)
            return;

        try
        {
            if (_hasJoinedSession && !string.IsNullOrWhiteSpace(GameCode) && IsConnected)
                await _hub!.InvokeAsync("LeaveSession", GameCode);
            await _hub.StopAsync();
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Error occurred while disconnecting from the hub.");
        }
        finally
        {
            await _hub.DisposeAsync();
            _hub = null;
            ClearSession();
        }
    }

    private async Task EnsureConnectedAsync()
    {
        if (_hub?.State == HubConnectionState.Connected)
            return;

        if (string.IsNullOrWhiteSpace(_accessToken))
            throw new InvalidOperationException("Authenticate the guest user before connecting to SignalR.");

        if (_hub is not null)
            await DisconnectAsync();

        var hubUrl = _baseUrl.EndsWith("/gamehub", StringComparison.OrdinalIgnoreCase)
            ? _baseUrl
            : $"{_baseUrl}/gamehub";

        _hub = new HubConnectionBuilder()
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
        _hub.On<ExplorerMovedEvent>("ExplorerMoved", value => ExplorerMoved?.Invoke(value));
        _hub.On<ExplorerConvertedToCampEvent>(
            "ExplorerConvertedToCamp",
            value => ExplorerConvertedToCamp?.Invoke(value));
        _hub.On<ProgressAdvancedEvent>("ProgressAdvanced", value => ProgressAdvanced?.Invoke(value));
        _hub.On<WinnerCheckedEvent>("WinnerChecked", value => WinnerChecked?.Invoke(value));
        _hub.On<PlayerReconnectedEvent>("PlayerReconnected", value => PlayerReconnected?.Invoke(value));

        _hub.On<InitialPlacementSubmittedEvent>(
            "InitialPlacementSubmitted",
            value => InitialPlacementSubmitted?.Invoke(value));

        await _hub.StartAsync();
    }

    private async Task<(bool Ok, string? Error)> InvokeGameMethodAsync(
        string methodName,
        bool clearSessionOnSuccess,
        params object[] args)
    {
        if (string.IsNullOrWhiteSpace(GameCode))
        {
            ClearSession();
            return (false, "Вы не подключены к игре.");
        }

        try
        {
            await EnsureConnectedAsync();

            var invocationArgs = new object[args.Length + 1];
            invocationArgs[0] = GameCode!;
            Array.Copy(args, 0, invocationArgs, 1, args.Length);

            // Вызываем через перегрузки InvokeAsync с позиционными аргументами:
            // InvokeAsync(method, argsArray) принял бы массив за один аргумент,
            // а InvokeCoreAsync с typeof(void) падает на разборе пустого ответа.
            await InvokeHubMethodAsync(methodName, invocationArgs);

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
            return Fail(ex);
        }
    }

    private Task InvokeHubMethodAsync(string methodName, object?[] args) => args.Length switch
    {
        1 => _hub!.InvokeAsync(methodName, args[0]),
        2 => _hub!.InvokeAsync(methodName, args[0], args[1]),
        3 => _hub!.InvokeAsync(methodName, args[0], args[1], args[2]),
        4 => _hub!.InvokeAsync(methodName, args[0], args[1], args[2], args[3]),
        _ => throw new InvalidOperationException(
            $"Unsupported argument count {args.Length} for hub method {methodName}."),
    };

    public async Task AuthenticateForDevelopmentAsync()
    {
        var response = await _httpClient.PostAsJsonAsync(
            $"{_baseUrl}/api/auth/dev/login",
            new
            {
                username = "dev",
                password = ""
            });

        if (!response.IsSuccessStatusCode)
        {
            var error = await response.Content.ReadAsStringAsync();

            throw new HttpRequestException(
                $"Development login failed: {response.StatusCode}. {error}");
        }

        _accessToken = await response.Content.ReadAsStringAsync();

        if (string.IsNullOrWhiteSpace(_accessToken))
        {
            throw new InvalidOperationException(
                "Development login returned an empty token.");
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

    private void ClearSession()
    {
        GameCode = null;
        PlayerCount = 0;
        _hasJoinedSession = false;
    }

    public async ValueTask DisposeAsync() => await DisconnectAsync();
}

public sealed record PlayerDto(Guid Id, string Name);
public sealed record GameStartedEvent(Guid? CurrentPlayerId, TurnPhase CurrentPhase);
public sealed record TurnChangedEvent(Guid NextPlayerId, string NextPlayerUsername);
public sealed record RollPhaseCompletedEvent(Guid PlayerId, int DiceRoll);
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
public sealed record SevenRolledEvent(Guid PlayerId, int DiceRoll, List<PendingDecisionEvent> PendingDecisions);
public sealed record PendingDecisionEvent(Guid PlayerId, string DecisionType, int RequiredCount);
public sealed record DiscardResourcesSubmittedEvent(Guid PlayerId);
public sealed record TradeDecisionSubmittedEvent(
    Guid SourcePlayerId,
    Guid TargetPlayerId,
    Guid TradeId,
    bool IsAccepted);
public sealed record PlayerReconnectedEvent(string code);
public sealed record InitialPlacementSubmittedEvent(
    Guid PlayerId,
    AxialCoords NodeCoords,
    Guid? NextPlayerId,
    GameStatus Status,
    TurnPhase Phase);
