using System.IO.Pipelines;
using System.Text.Json;
using System.Text.Json.Serialization;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

namespace GameServer;

/// <summary>A private MCP session whose tools are bound to exactly one server-owned bot decision.</summary>
internal static class GameMcpDecision
{
    internal static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() }
    };

    internal static async Task<BotStep> RunAsync(BotPlan plan, IModelBotPolicy policy,
        Func<BotModelDecision, BotStep> submit, CancellationToken token)
    {
        var requests = new Pipe();
        var responses = new Pipe();
        using var lifetime = CancellationTokenSource.CreateLinkedTokenSource(token);
        lifetime.CancelAfter(TimeSpan.FromSeconds(7));
        var gate = new object();
        BotStep outcome = new(false, Array.Empty<BotEvent>());
        BotModelDecision? decision = null;
        bool Submit(int action_id, string revision)
        {
            lock (gate)
            {
                if (lifetime.IsCancellationRequested || outcome.Applied || decision == null ||
                    decision.ActionId != action_id || revision != plan.Revision ||
                    !plan.Choices.Any(c => c.Id == action_id))
                    return false;
                outcome = submit(decision);
                return outcome.Applied;
            }
        }

        static McpServerTool Tool(string name, string description, Delegate handler) =>
            McpServerTool.Create(handler, new() { Name = name, Description = description });

        using var serverInput = requests.Reader.AsStream();
        using var serverOutput = responses.Writer.AsStream();
        using var clientOutput = requests.Writer.AsStream();
        using var clientInput = responses.Reader.AsStream();
        await using var server = McpServer.Create(new StreamServerTransport(serverInput, serverOutput), new()
        {
            ServerInfo = new() { Name = "board-game-bot", Version = "1" },
            ToolCollection = [
                Tool("get_game_view", "Get the board and resources visible to this bot on this decision.",
                    () => JsonSerializer.Serialize(plan.View, Json)),
                Tool("list_legal_actions", "List server-generated actions and the snapshot revision.",
                    () => JsonSerializer.Serialize(new { plan.Revision, plan.Choices }, Json)),
                Tool("get_bot_memory", "Read this bot's strategy and executed actions for this decision only.",
                    () => JsonSerializer.Serialize(plan.Memory, Json)),
                Tool("submit_action", "Apply one action from this decision if its revision is still current.",
                    Submit)
            ]
        });
        var serverTask = server.RunAsync(lifetime.Token);
        try
        {
            await using var client = await McpClient.CreateAsync(new StreamClientTransport(clientOutput, clientInput),
                cancellationToken: lifetime.Token);
            async Task<string> ReadTool(string name)
            {
                var response = await client.CallToolAsync(name, cancellationToken: lifetime.Token);
                if (response.IsError == true || response.Content.OfType<TextContentBlock>().FirstOrDefault() is not { } text)
                    throw new InvalidOperationException("MCP read tool did not return text.");
                return text.Text;
            }

            var view = await ReadTool("get_game_view");
            var actionList = await ReadTool("list_legal_actions");
            var memory = await ReadTool("get_bot_memory");
            var selected = await policy.ChooseAsync(new(view, actionList, memory, plan.RoundBudget), lifetime.Token).WaitAsync(lifetime.Token);
            lock (gate)
                decision = selected;
            if (selected is { ActionId: var actionId } && plan.Choices.Any(c => c.Id == actionId))
                await client.CallToolAsync("submit_action", new Dictionary<string, object?>
                {
                    ["action_id"] = actionId,
                    ["revision"] = plan.Revision
                }, cancellationToken: lifetime.Token);
        }
        finally
        {
            await lifetime.CancelAsync();
            try { await serverTask; }
            catch (OperationCanceledException) when (lifetime.IsCancellationRequested) { }
        }
        lock (gate)
            return outcome;
    }
}
