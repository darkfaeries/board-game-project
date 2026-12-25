using System.Security.Claims;
using GameServer;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.SignalR;
using WebAPI.API;

namespace WebAPI.API.V1;

[ApiController]
[Authorize]
[Route("api/sessions/{code}/bots")]
public class BotsController : ControllerBase
{
    private readonly IGameStore _store;
    private readonly BotRegistry _bots;
    private readonly IHubContext<GameHub> _hub;

    public BotsController(IGameStore store, BotRegistry bots, IServiceProvider services)
    {
        _store = store;
        _bots = bots;
        _hub = services.GetRequiredService<IHubContext<GameHub>>();
    }

    [HttpPost]
    public async Task<IActionResult> Add(string code, [FromQuery] string kind = "random")
    {
        if (kind is not ("random" or "ai"))
            return BadRequest(new { error = "Unknown bot type." });
        var session = _store.GetSession(code);
        if (session == null)
            return NotFound();

        var claim = User.FindFirstValue(ClaimTypes.NameIdentifier)
            ?? User.FindFirstValue("sub");

        Player bot;
        lock (session.Gate)
        {
            if (!Guid.TryParse(claim, out var userId) ||
                !session.IsParticipatingOwner(userId))
                return Forbid();

            try
            {
                bot = _bots.Add(session, useModel: kind == "ai");
            }
            catch (InvalidOperationException ex)
            {
                return Conflict(new { error = ex.Message });
            }
        }
        await _hub.Clients.Group(code).SendAsync("PlayerCountChanged", session.GetPlayers().Length);

        return Ok(new { bot.Id, bot.Name, bot.Color });
    }
}
