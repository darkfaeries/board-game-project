using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using System.Security.Claims;
using GameServer;

namespace WebAPI.API.V1;

[ApiController]
[Authorize]
[Route("api/achievements")]
public class AchievementController(AchievementService achievements) : ControllerBase
{
    [HttpGet("me")]
    public async Task<ActionResult<IReadOnlyList<AchievementDto>>> GetMine()
    {
        var username = User.FindFirstValue(ClaimTypes.Name);
        if (string.IsNullOrWhiteSpace(username))
            return Unauthorized();

        return Ok(await achievements.GetPlayerAchievementsAsync(username));
    }
}
