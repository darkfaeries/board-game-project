using Microsoft.AspNetCore.SignalR;
using Microsoft.AspNetCore.SignalR.Client;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using System.Net.Http.Json;
using System.Text.Json;

namespace GameClient;

public class GameClient
{
    private readonly string _baseUrl;
    private readonly ILogger<GameClient> _logger;
    private HubConnection? _hub;
    private readonly HttpClient _httpClient;
    private string? _accessToken;

    public string? GameCode { get; private set; }
    public int PlayerCount { get; private set; }
    public bool IsConnected => _hub?.State == HubConnectionState.Connected;

    public event Action<int>? PlayerCountChanged;
    public event Action<GameStartedEvent>? GameStarted;
    public event Action<SetupDiceRolledEvent>? SetupDiceRolled;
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
            return (true, null);
        }
        catch (Exception ex)
        {
            return Fail(ex);
        }
    }

    public Task<(bool Ok, string? Error)> StartGameAsync() =>
        InvokeGameMethodAsync("StartGame", false);

    public Task<(bool Ok, string? Error)> RollSetupDiceAsync() =>
        InvokeGameMethodAsync("RollSetupDice", false);

    public async Task<(bool Ok, string? Error)> ConnectAsync(string gameCode)
    {
        if (string.IsNullOrWhiteSpace(gameCode))
        {
            ClearSession();
            return (false, "Game code cannot be empty.");
        }

        try
        {
            await EnsureConnectedAsync();

            var code = gameCode.Trim().ToUpperInvariant();
            var players = await _hub!.InvokeAsync<int>("JoinSession", code);

            GameCode = code;
            PlayerCount = players;
            return (true, null);
        }
        catch (Exception ex)
        {
            return Fail(ex);
        }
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

        if (_hub is not null)
            await DisconnectAsync();

        _hub = new HubConnectionBuilder()
        .WithUrl(
            $"{_baseUrl}/gamehub",
            options =>
            {
                options.AccessTokenProvider = () =>
                    Task.FromResult(_accessToken);
            })
        .WithAutomaticReconnect()
        .Build();

        _hub.On<JsonElement>("PlayerCountChanged", payload =>
        {
            PlayerCount = payload.ValueKind == JsonValueKind.Array
                ? payload.GetArrayLength()
                : payload.GetInt32();
            PlayerCountChanged?.Invoke(PlayerCount);
        });
        _hub.On<GameStartedEvent>("GameStarted", value => GameStarted?.Invoke(value));
        _hub.On<SetupDiceRolledEvent>(
            "SetupDiceRolled",
            value => SetupDiceRolled?.Invoke(value));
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
            return (false, "You are not connected to a session.");
        }

        try
        {
            await EnsureConnectedAsync();

            var invocationArgs = new object[args.Length + 1];
            invocationArgs[0] = GameCode!;
            Array.Copy(args, 0, invocationArgs, 1, args.Length);

            await _hub!.InvokeAsync(methodName, invocationArgs);

            if (clearSessionOnSuccess)
                ClearSession();

            return (true, null);
        }
        catch (Exception ex)
        {
            return Fail(ex);
        }
    }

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
            HubException => $"Hub Error: {ex.Message}",
            HttpRequestException => $"Network Error: {ex.Message}",
            _ => $"Unexpected Error: {ex.Message}",
        };

        return (false, message);
    }

    private void ClearSession()
    {
        GameCode = null;
        PlayerCount = 0;
    }
}

public sealed record GameStartedEvent(Guid? CurrentPlayerId, TurnPhase CurrentPhase);
public sealed record SetupDiceRolledEvent(
    Guid PlayerId,
    int DiceRoll,
    bool OrderFinalized,
    Guid[] PlayersToRollNext,
    Guid[] SetupPlayerOrder);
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
public sealed record SevenRolledEvent(Guid Id, int DiceRoll, List<PendingDecisionEvent> PendingDecisions);
public sealed record PendingDecisionEvent(Guid PlayerId, string DecisionType, int RequiredCount);
public sealed record DiscardResourcesSubmittedEvent(Guid Id);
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
