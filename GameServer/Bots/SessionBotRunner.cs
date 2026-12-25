using System.Collections.Concurrent;
using Microsoft.AspNetCore.SignalR;
using WebAPI.API;

namespace GameServer;

internal sealed class SessionBotRunner : IAsyncDisposable
{
    private readonly BotRegistry _registry;
    private readonly IGameStore _store;
    private readonly IServiceScopeFactory _scopes;
    private readonly IHubContext<GameHub> _hub;
    private readonly ILogger<SessionBotRunner> _logger;
    private readonly CancellationTokenSource _cancellation;

    public GameSession Session { get; }
    public ConcurrentDictionary<Guid, RandomBotAgent> Agents { get; }
    public Task Completion { get; }

    public SessionBotRunner(
        GameSession session,
        ConcurrentDictionary<Guid, RandomBotAgent> agents,
        BotRegistry registry,
        IGameStore store,
        IServiceScopeFactory scopes,
        IHubContext<GameHub> hub,
        ILogger<SessionBotRunner> logger,
        CancellationToken stoppingToken)
    {
        Session = session;
        Agents = agents;
        _registry = registry;
        _store = store;
        _scopes = scopes;
        _hub = hub;
        _logger = logger;
        _cancellation = CancellationTokenSource.CreateLinkedTokenSource(stoppingToken);
        Completion = RunAsync(_cancellation.Token);
    }

    private async Task RunAsync(CancellationToken token)
    {
        try
        {
            using var timer = new PeriodicTimer(TimeSpan.FromMilliseconds(500));
            while (await timer.WaitForNextTickAsync(token))
            {
                if (!IsSessionActive() || Agents.IsEmpty) return;

                foreach (var (id, agent) in Agents)
                {
                    try
                    {
                        if (!CanAct(id)) continue;

                        // Never hold the room lock while waiting or publishing events.
                        await Task.Delay(TimeSpan.FromSeconds(1), token);
                        if (!IsSessionActive()) return;
                        if (!CanAct(id) || !Agents.TryGetValue(id, out var current) ||
                            !ReferenceEquals(current, agent)) continue;

                        using var scope = _scopes.CreateScope();
                        var events = agent.Step(Session,
                            scope.ServiceProvider.GetRequiredService<IGameService>(),
                            scope.ServiceProvider.GetRequiredService<IPlayerService>(),
                            scope.ServiceProvider.GetRequiredService<ITurnService>(),
                            scope.ServiceProvider.GetRequiredService<ILogger<RandomBotAgent>>());

                        foreach (var item in events)
                            await _hub.Clients.Group(Session.Code).SendAsync(item.Name, item.Payload, token);

                        if (events.Any(e => e.Name == "WinnerChecked"))
                        {
                            _registry.Forget(Session.Code);
                            return;
                        }
                    }
                    catch (OperationCanceledException) when (token.IsCancellationRequested)
                    {
                        throw;
                    }
                    catch (Exception ex)
                    {
                        _logger.LogError(ex,
                            "[BOT][{BotId}] Room={RoomCode} Bot stopped after an error", id, Session.Code);
                        Agents.TryRemove(id, out _);
                    }
                }
            }
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            // Room removed, automation stopped, or server shutting down.
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "[BOT] Room={RoomCode} Session bot runner stopped after an error", Session.Code);
            _registry.Forget(Session.Code);
        }
    }

    internal bool IsSessionActive()
    {
        if (!_registry.IsRegistered(Session.Code, Agents))
            return false;

        if (!ReferenceEquals(_store.GetSession(Session.Code), Session))
            return false;

        lock (Session.Gate)
            return Session.GetGameState().Status != GameStatus.Finished;
    }

    private bool CanAct(Guid playerId)
    {
        lock (Session.Gate)
        {
            var state = Session.GetGameState();
            if (state.GetPlayer(playerId) == null ||
                state.Status is not (GameStatus.Setup or GameStatus.Playing)) return false;

            if (state.Status == GameStatus.Setup && state.Phase == TurnPhase.SetupRoll)
                return state.PlayersToRollSetupDice.Contains(playerId);

            if (state.PendingDecisions.Any(d =>
                d is DiscardResourcesDecision && d.PlayerId == playerId ||
                d is TradeDecision trade && trade.TargetPlayerId == playerId)) return true;
            if (state.CurrentPlayerId != playerId) return false;
            if (state.PendingDecisions.FirstOrDefault() is ExplorationDecision exploration)
                return exploration.PlayerId == playerId;
            return state.PendingDecisions.Count == 0 && state.PendingExplorerMove == null;
        }
    }

    public async ValueTask DisposeAsync()
    {
        try
        {
            await _cancellation.CancelAsync();
            await Completion;
        }
        finally
        {
            _cancellation.Dispose();
        }
    }
}
