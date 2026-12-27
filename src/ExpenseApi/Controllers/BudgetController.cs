using System.Security.Claims;
using ExpenseApi.Common;
using ExpenseApi.DTOs;
using ExpenseApi.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace ExpenseApi.Controllers;

[ApiController]
[Route("api/budgets")]
[Authorize]
public class BudgetController(IBudgetService budgetService) : ControllerBase
{
    private int CurrentUserId => int.Parse(User.FindFirstValue(ClaimTypes.NameIdentifier)!);

    /// <summary>按月查看各部门预算执行总览（Admin / Finance；不传 month 默认当前月）</summary>
    [HttpGet]
    public async Task<ActionResult<ApiResult<BudgetOverviewDto>>> Overview([FromQuery] string? month)
    {
        var result = await budgetService.GetOverviewAsync(CurrentUserId, month);
        return Ok(ApiResult<BudgetOverviewDto>.Ok(result));
    }

    /// <summary>设置/调整部门月度预算额度（仅 Admin；不存在则创建，存在则更新）</summary>
    [HttpPut("{departmentId:int}")]
    public async Task<ActionResult<ApiResult<DepartmentBudgetItemDto>>> Upsert(
        int departmentId, [FromQuery] string? month, UpdateBudgetRequest request)
    {
        var result = await budgetService.UpsertBudgetAsync(CurrentUserId, departmentId, month, request);
        return Ok(ApiResult<DepartmentBudgetItemDto>.Ok(result, "部门预算已保存"));
    }
}
