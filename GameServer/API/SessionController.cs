using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Authorization;
using GameServer;
using Microsoft.AspNetCore.SignalR;
using System.Security.Claims;
using WebAPI.API;

namespace WebAPI.API.V1;

[ApiController]
[Authorize]
[Route("api/sessions")]
public class SessionController(IGameStore store) : ControllerBase
{
    [HttpGet("{code}")]
    public IActionResult GetSession(string code)
    {
        var session = store.GetSession(code);
        if (session == null)
        {
            return NotFound();
        }
        return Ok(session);
    }

    [HttpPost("{code}/name")]
    public async Task<IActionResult> SetSessionName(string code, [FromBody] string name,
        [FromServices] IServiceProvider services)
    {
        var session = store.GetSession(code);
        if (session == null) return NotFound();

        var user = User.FindFirstValue(ClaimTypes.NameIdentifier) ?? User.FindFirstValue("sub");
        name = name.Trim();
        if (name.Length > GameConstants.MaxRoomNameLength) return BadRequest();

        lock (session.Gate)
        {
            var state = session.GetGameState();
            if (!Guid.TryParse(user, out var owner) || state.Players.FirstOrDefault()?.Id != owner)
                return Forbid();
            if (state.Status != GameStatus.WaitingForPlayers) return Conflict();
            session.Name = name;
        }

        var hub = services.GetRequiredService<IHubContext<GameHub>>();
        await hub.Clients.Group(code).SendAsync("RoomNameChanged");
        return Ok();
    }

    [HttpGet("{code}/players/{playerId}/victory-points")]
    public IActionResult GetVictoryPoints(string code, Guid playerId)
    {
        var session = store.GetSession(code);
        if (session == null) return NotFound();

        lock (session.Gate)
        {
            if (session.GetGameState().GetPlayer(playerId) == null) return NotFound();
            return Ok(session.CalculateVictoryPoints(playerId));
        }
    }

    [HttpGet("{code}/board")]
    public IActionResult GetBoard(string code)
    {
        var session = store.GetSession(code);
        if (session == null)
        {
            return NotFound();
        }
        return Ok(session.GetGameState().Board);
    }

    [HttpGet("{code}/players")]
    public IActionResult GetPlayers(string code, bool includeExploration = false)
    {
        var session = store.GetSession(code);
        if (session == null)
        {
            return NotFound();
        }

        lock (session.Gate)
        {
            var state = session.GetGameState();
            var players = state.Players.Select(player => new
            {
                player.Id,
                player.Name,
                player.Color,
                player.Resources,
                player.Progress,
                player.TribesCollected,
                VictoryPoints = session.CalculateVictoryPoints(player.Id),
                CampPositions = state.Board.CampPositions
                    .Where(position => position.Value == player.Id)
                    .Select(position => position.Key).ToArray(),
                ExplorerPositions = state.Board.ExplorerPositions
                    .Where(position => position.Value == player.Id)
                    .Select(position => position.Key).ToArray()
            }).ToArray();

            if (includeExploration)
                return Ok(new
                {
                    players,
                    exploration = ExplorationSnapshot.FromState(state),
                    roomName = session.Name,
                    setup = state.Status == GameStatus.Setup ? new
                    {
                        state.Phase,
                        state.CurrentPlayerId,
                        Rolls = new Dictionary<Guid, int>(state.LatestSetupRolls),
                        PlayersToRoll = state.PlayersToRollSetupDice.ToArray(),
                        Order = state.SetupPlayerOrder
                    } : null
                });

            return Ok(players);
        }
    }

    [HttpGet("{code}/players/{playerId}")]
    public IActionResult GetPlayer(string code, Guid playerId)
    {
        var session = store.GetSession(code);
        if (session == null)
        {
            return NotFound();
        }
        var player = session.GetGameState().Players.FirstOrDefault(p => p.Id == playerId);
        if (player == null)
        {
            return NotFound();
        }
        return Ok(player);
    }

    [HttpGet]
    public IActionResult GetAllSessions()
    {
        var sessions = store.GetSessions();
        return Ok(sessions);
    }
}
