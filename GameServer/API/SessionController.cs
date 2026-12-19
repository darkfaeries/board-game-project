using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Authorization;
using GameServer;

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
                CampPositions = state.Board.CampPositions
                    .Where(position => position.Value == player.Id)
                    .Select(position => position.Key).ToArray(),
                ExplorerPositions = state.Board.ExplorerPositions
                    .Where(position => position.Value == player.Id)
                    .Select(position => position.Key).ToArray()
            }).ToArray();

            if (includeExploration)
                return Ok(new { players, exploration = ExplorationSnapshot.FromState(state) });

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
