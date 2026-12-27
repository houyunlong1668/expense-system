using System.Security.Claims;
using ExpenseApi.Common;
using ExpenseApi.DTOs;
using ExpenseApi.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace ExpenseApi.Controllers;

[ApiController]
[Route("api/stats")]
[Authorize]
public class StatsController(IStatsService statsService) : ControllerBase
{
    private int CurrentUserId => int.Parse(User.FindFirstValue(ClaimTypes.NameIdentifier)!);

    /// <summary>统计报表总览：近 N 个自然月已完成单据的趋势、部门排行、科目占比</summary>
    [HttpGet("overview")]
    public async Task<ActionResult<ApiResult<StatsOverviewDto>>> Overview([FromQuery] int months = 6)
    {
        var result = await statsService.GetOverviewAsync(CurrentUserId, months);
        return Ok(ApiResult<StatsOverviewDto>.Ok(result));
    }
}
