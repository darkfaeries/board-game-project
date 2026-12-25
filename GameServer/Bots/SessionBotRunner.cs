using System.Collections.Concurrent;
using System.Text.Json;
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
    private readonly IModelBotPolicy _policy;
    private readonly HashSet<Guid> _failedAgents = new();
    private readonly CancellationTokenSource _cancellation;
    private readonly CancellationToken _serverStopping;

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
        IModelBotPolicy policy,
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
        _policy = policy;
        _serverStopping = stoppingToken;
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
                    if (_failedAgents.Contains(id)) continue;
                    try
                    {
                        if (!CanAct(id)) continue;

                        // Never hold the room lock while waiting or publishing events.
                        await Task.Delay(TimeSpan.FromSeconds(1), token);
                        if (!IsSessionActive()) return;
                        if (!CanAct(id) || !Agents.TryGetValue(id, out var current) ||
                            !ReferenceEquals(current, agent)) continue;

                        using var scope = _scopes.CreateScope();
                        var services = scope.ServiceProvider;
                        var events = await StepAsync(agent, services.GetRequiredService<IGameService>(),
                            services.GetRequiredService<IPlayerService>(), services.GetRequiredService<ITurnService>(),
                            services.GetRequiredService<ILogger<RandomBotAgent>>(), token);

                        var winningStep = events.Any(e => e.Name == "WinnerChecked");
                        foreach (var item in events)
                            await _hub.Clients.Group(Session.Code).SendAsync(item.Name, item.Payload,
                                winningStep ? _serverStopping : token);

                        if (winningStep)
                        {
                            _registry.CompleteSession(Session);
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
                        _failedAgents.Add(id);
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
            // BotWorker may recreate the runner; keep agents and their memory registered.
        }
    }

    private async Task<IReadOnlyList<BotEvent>> StepAsync(RandomBotAgent agent, IGameService game,
        IPlayerService players, ITurnService turns, ILogger<RandomBotAgent> logger, CancellationToken token)
    {
        BotPlan? plan = null;
        var localReason = agent.UsesModel ? "model-disabled" : "random-bot";
        lock (Session.Gate)
        {
            if (!CanApply())
                return Array.Empty<BotEvent>();
            if (agent.UsesModel && _policy.IsEnabled)
            {
                localReason = "forced-or-no-choice";
                plan = agent.Preview(Session, game, players, turns, logger);
            }
        }

        bool CanApply() => !token.IsCancellationRequested && IsSessionActive() &&
            Agents.TryGetValue(agent.PlayerId, out var current) && ReferenceEquals(agent, current) &&
            CanAct(agent.PlayerId);

        BotStep Apply(BotPlan? expected, int? id, BotModelDecision? decision = null)
        {
            lock (Session.Gate)
                return CanApply() ? agent.Apply(Session, game, players, turns, expected, id, logger, decision)
                    : new(false, Array.Empty<BotEvent>());
        }

        if (plan is { Choices.Count: > 1 })
        {
            localReason = "selection-not-applied";
            BotStep? applied = null;
            try
            {
                var result = await GameMcpDecision.RunAsync(plan, _policy, decision =>
                {
                    var step = Apply(plan, decision.ActionId, decision);
                    if (step.Applied)
                        applied = step;
                    if (_logger.IsEnabled(LogLevel.Information))
                        _logger.LogInformation("[BOT_MODEL_DECISION] Room={RoomCode} Bot={BotId} ActionId={ActionId} Action={Action} Applied={Applied} ProposedPlan={ProposedPlan}",
                            Session.Code, agent.PlayerId, decision.ActionId,
                            plan.Choices.First(choice => choice.Id == decision.ActionId).Action, step.Applied,
                            JsonSerializer.Serialize(decision.ProposedStrategy, GameMcpDecision.Json));
                    return step;
                }, token);
                if (result.Applied)
                    return result.Events;
            }
            catch (Exception) when (applied is { Applied: true })
            {
                // The room can close after submit_action commits but before MCP acknowledges it.
                return applied.Events;
            }
            catch (Exception ex) when (!token.IsCancellationRequested)
            {
                localReason = "decision-error";
                _logger.LogWarning("MCP decision did not complete ({Failure}); using local policy if still needed.",
                    ex.GetType().Name);
            }
            if (applied is { Applied: true })
                return applied.Events; // The action committed, but its MCP response may have been lost.
        }

        token.ThrowIfCancellationRequested();
        _logger.LogDebug("[BOT_MODEL] Room={RoomCode} Bot={BotId} LocalReason={LocalReason}",
            Session.Code, agent.PlayerId, localReason);
        // Recompute current legal actions; don't reuse any stale model selection.
        return Apply(null, null).Events;
    }

    internal bool HasCommittedVictory()
    {
        lock (Session.Gate)
            return Session.GetGameState().WinnerPlayerId is Guid winner && Agents.ContainsKey(winner);
    }

    internal bool IsSessionActive()
    {
        if (!_registry.IsRegistered(Session.Code, Agents))
            return false;

        if (!ReferenceEquals(_store.GetSession(Session.Code), Session))
            return false;

        lock (Session.Gate)
            return !Session.IsRemoved && Session.GetGameState().Status != GameStatus.Finished && Session.HasHumanPlayers;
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
