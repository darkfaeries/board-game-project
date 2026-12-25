using Microsoft.AspNetCore.SignalR;
using WebAPI.API;

namespace GameServer;

internal sealed class BotWorker(
    BotRegistry registry,
    IGameStore store,
    IServiceScopeFactory scopes,
    IHubContext<GameHub> hub,
    IModelBotPolicy policy,
    ILoggerFactory loggers
) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var runners = new Dictionary<string, SessionBotRunner>();
        try
        {
            using var timer = new PeriodicTimer(TimeSpan.FromMilliseconds(500));
            while (await timer.WaitForNextTickAsync(stoppingToken))
            {
                registry.Prune(store);
                var sessions = registry.Sessions.ToDictionary();
                foreach (var (code, runner) in runners.ToArray())
                {
                    if (runner.Completion.IsCompleted ||
                        !sessions.TryGetValue(code, out var agents) ||
                        !ReferenceEquals(agents, runner.Agents) ||
                        !runner.IsSessionActive())
                    {
                        // A winning step can still be returning from MCP or publishing to SignalR.
                        if (!runner.Completion.IsCompleted && runner.HasCommittedVictory())
                            continue;
                        runners.Remove(code);
                        await runner.DisposeAsync();
                    }
                }

                foreach (var (code, agents) in sessions)
                {
                    if (!registry.IsRegistered(code, agents))
                        continue;

                    var session = store.GetSession(code);
                    if (session == null)
                    {
                        continue;
                    }

                    lock (session.Gate)
                    {
                        if (session.GetGameState().Status == GameStatus.Finished || agents.IsEmpty ||
                            !session.HasHumanPlayers)
                            continue;
                    }

                    if (!runners.ContainsKey(code))
                    {
                        runners.Add(code, new SessionBotRunner(
                            session,
                            agents,
                            registry,
                            store,
                            scopes,
                            hub,
                            policy,
                            loggers.CreateLogger<SessionBotRunner>(),
                            stoppingToken));
                    }
                }
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // Normal server shutdown. Each runner has a linked cancellation token.
        }
        finally
        {
            await Task.WhenAll(
                runners.Values.Select(runner =>
                    runner.DisposeAsync().AsTask()));
        }
    }
}
