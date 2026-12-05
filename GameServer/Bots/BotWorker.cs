using Microsoft.AspNetCore.SignalR;
using WebAPI.API;

namespace GameServer;

internal sealed class BotWorker(
    BotRegistry registry,
    IGameStore store,
    IServiceScopeFactory scopes,
    IHubContext<GameHub> hub,
    ILogger<BotWorker> logger
) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromMilliseconds(500));
        while (await timer.WaitForNextTickAsync(stoppingToken))
        {
            foreach (var (code, agents) in registry.Sessions)
            {
                var session = store.GetSession(code);
                if (session == null)
                {
                    registry.Forget(code);
                    continue;
                }

                foreach (var (id, agent) in agents)
                {
                    try
                    {
                        if (!CanAct(session, id))
                            continue;

                        await Task.Delay(TimeSpan.FromSeconds(1), stoppingToken);

                        using var scope = scopes.CreateScope();
                        var events = agent.Step(session,
                            scope.ServiceProvider.GetRequiredService<IGameService>(),
                            scope.ServiceProvider.GetRequiredService<IPlayerService>(),
                            scope.ServiceProvider.GetRequiredService<ITurnService>(),
                            scope.ServiceProvider.GetRequiredService<ILogger<RandomBotAgent>>());

                        foreach (var item in events)
                            await hub.Clients.Group(code).SendAsync(item.Name, item.Payload, stoppingToken);

                        if (events.Any(e => e.Name == "WinnerChecked"))
                        {
                            registry.Forget(code);
                            break;
                        }
                    }
                    catch (Exception ex) when (ex is not OperationCanceledException)
                    {
                        logger.LogError(
                            ex,
                            "[BOT][{BotId}] Room={RoomCode} Bot stopped after an error",
                             id,
                             code
                        );

                        agents.TryRemove(id, out _);
                    }
                }
            }
        }
    }

    private static bool CanAct(GameSession session, Guid playerId)
    {
        lock (session.Gate)
        {
            var state = session.GetGameState();
            if (state.GetPlayer(playerId) == null ||
                state.Status is not (GameStatus.Setup or GameStatus.Playing))
                return false;

            if (state.PendingDecisions.Any(d =>
                d is DiscardResourcesDecision && d.PlayerId == playerId ||
                d is TradeDecision trade && trade.TargetPlayerId == playerId))
                return true;

            if (state.CurrentPlayerId != playerId)
                return false;

            if (state.PendingDecisions.FirstOrDefault() is ExplorationDecision exploration)
                return exploration.PlayerId == playerId;

            return state.PendingDecisions.Count == 0 && state.PendingExplorerMove == null;
        }
    }
}
