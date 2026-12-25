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

    [HttpPost("{code}/name")]
    public IActionResult SetSessionName(string code, [FromBody] string name)
    {
        var session = store.GetSession(code);
        if (session == null)
        {
            return NotFound();
        }
        session.Name = name;
        return Ok();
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
    public IActionResult GetPlayers(string code, [FromQuery] bool snapshot = false)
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
            return snapshot ? Ok(new { state.WinnerPlayerId, Players = players }) : Ok(players);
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
    [HttpGet("{code}/players/{playerId}/victory-points")]
    public IActionResult GetVictoryPoints(string code, Guid playerId)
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
        var victoryPoints = session.CalculateVictoryPoints(playerId);
        return Ok(victoryPoints);
    }

    [HttpGet]
    public IActionResult GetAllSessions()
    {
        var sessions = store.GetSessions();
        return Ok(sessions);
    }
}
