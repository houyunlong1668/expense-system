using System.Security.Claims;
using ExpenseApi.Common;
using ExpenseApi.Data;
using ExpenseApi.DTOs;
using ExpenseApi.Models;
using ExpenseApi.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.EntityFrameworkCore;

namespace ExpenseApi.Controllers;

[ApiController]
[Route("api/[controller]")]
public class AuthController(IAuthService authService, AppDbContext db) : ControllerBase
{
    [HttpPost("login")]
    [AllowAnonymous]
    [EnableRateLimiting("login")]
    public async Task<ActionResult<ApiResult<LoginResponse>>> Login(LoginRequest request)
    {
        var result = await authService.LoginAsync(request);
        return Ok(ApiResult<LoginResponse>.Ok(result, "登录成功"));
    }

    [HttpGet("me")]
    [Authorize]
    public async Task<ActionResult<ApiResult<UserInfoDto>>> Me()
    {
        var userId = int.Parse(User.FindFirstValue(ClaimTypes.NameIdentifier)!);
        var user = await db.Users.Include(u => u.Department).FirstAsync(u => u.Id == userId);
        return Ok(ApiResult<UserInfoDto>.Ok(AuthService.ToInfo(user)));
    }
}

[ApiController]
[Route("api/[controller]")]
[Authorize]
public class DictionariesController(AppDbContext db) : ControllerBase
{
    [HttpGet("departments")]
    public async Task<ActionResult<ApiResult<List<DictItemDto>>>> Departments()
    {
        var list = await db.Departments.OrderBy(d => d.Code)
            .Select(d => new DictItemDto(d.Id, d.Code, d.Name, 0)).ToListAsync();
        return Ok(ApiResult<List<DictItemDto>>.Ok(list));
    }

    [HttpGet("categories")]
    public async Task<ActionResult<ApiResult<List<DictItemDto>>>> Categories()
    {
        var list = await db.ExpenseCategories.Where(c => c.IsEnabled).OrderBy(c => c.SortOrder)
            .Select(c => new DictItemDto(c.Id, c.Code, c.Name, c.DefaultTaxRate)).ToListAsync();
        return Ok(ApiResult<List<DictItemDto>>.Ok(list));
    }
}

[ApiController]
[Route("api/[controller]")]
[Authorize]
public class ClaimsController(IClaimService claimService, IProgressEventBus progressEvents) : ControllerBase
{
    private int CurrentUserId => int.Parse(User.FindFirstValue(ClaimTypes.NameIdentifier)!);

    [HttpGet("my")]
    public async Task<ActionResult<ApiResult<List<ClaimSummaryDto>>>> My()
    {
        var list = await claimService.GetMyClaimsAsync(CurrentUserId);
        return Ok(ApiResult<List<ClaimSummaryDto>>.Ok(list));
    }

    [HttpGet("{id:int}")]
    public async Task<ActionResult<ApiResult<ClaimDetailDto>>> Detail(int id)
    {
        var result = await claimService.GetDetailAsync(CurrentUserId, id);
        return Ok(ApiResult<ClaimDetailDto>.Ok(result));
    }

    [HttpPost("draft")]
    public async Task<ActionResult<ApiResult<ClaimDetailDto>>> CreateDraft(CreateDraftRequest request)
    {
        var result = await claimService.CreateDraftAsync(CurrentUserId, request);
        progressEvents.Publish("claim", result.Id);
        return Ok(ApiResult<ClaimDetailDto>.Ok(result, "草稿保存成功"));
    }

    [HttpPut("{id:int}")]
    public async Task<ActionResult<ApiResult<ClaimDetailDto>>> Update(int id, UpdateClaimRequest request)
    {
        var result = await claimService.UpdateClaimAsync(CurrentUserId, id, request);
        progressEvents.Publish("claim", id);
        return Ok(ApiResult<ClaimDetailDto>.Ok(result, "报销单修改成功"));
    }

    [HttpDelete("{id:int}")]
    public async Task<ActionResult<ApiResult>> Delete(int id)
    {
        await claimService.DeleteDraftAsync(CurrentUserId, id);
        progressEvents.Publish("claim", id);
        return Ok(ApiResult.Ok("草稿已删除"));
    }

    [HttpPost("{id:int}/cancel")]
    public async Task<ActionResult<ApiResult<ClaimDetailDto>>> Cancel(int id)
    {
        var result = await claimService.VoidClaimAsync(CurrentUserId, id);
        progressEvents.Publish("claim", id);
        return Ok(ApiResult<ClaimDetailDto>.Ok(result, "单据已作废"));
    }

    [HttpPost("{id:int}/submit")]
    public async Task<ActionResult<ApiResult<ClaimDetailDto>>> Submit(int id)
    {
        var result = await claimService.SubmitAsync(CurrentUserId, id);
        progressEvents.Publish("claim", id);
        return Ok(ApiResult<ClaimDetailDto>.Ok(result, "提交审批成功"));
    }

    [HttpPost("{id:int}/withdraw")]
    public async Task<ActionResult<ApiResult<ClaimDetailDto>>> Withdraw(int id)
    {
        var result = await claimService.WithdrawAsync(CurrentUserId, id);
        progressEvents.Publish("claim", id);
        return Ok(ApiResult<ClaimDetailDto>.Ok(result, "单据已撤回，可修改后重新提交或作废"));
    }

    [HttpPost("invoice-check")]
    public async Task<ActionResult<ApiResult<List<InvoiceConflictDto>>>> InvoiceCheck(CheckInvoiceRequest request)
    {
        var result = await claimService.CheckInvoiceConflictsAsync(CurrentUserId, request);
        return Ok(ApiResult<List<InvoiceConflictDto>>.Ok(result));
    }
}
