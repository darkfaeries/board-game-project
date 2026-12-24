using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Authorization;
using GameServer;

namespace WebAPI.API.V1;

[ApiController]
[Authorize]
[Route("api/leaderboard")]
public class LeaderboardController(IRepository<UserStats> _stats) : ControllerBase
{
    [HttpGet("{limit}")]
    public IActionResult GetLeaderboard(int limit)
    {
        if (limit <= 0)
        {
            return BadRequest("Limit must be a positive integer.");
        }
        var leaderboard = _stats.GetAll()
            .OrderByDescending(stats => stats.Wins)
            .ThenBy(stats => stats.Losses)
            .Select(stats => new
            {
                stats.Username,
                stats.TotalGames,
                stats.Wins,
                stats.Losses,
                stats.CurrentWinStreak,
                stats.FriendsAdded
            })
            .Take(limit)
            .ToList();

        return Ok(leaderboard);
    }
}