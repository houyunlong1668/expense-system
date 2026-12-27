using System.Security.Claims;
using ExpenseApi.Common;
using ExpenseApi.DTOs;
using ExpenseApi.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace ExpenseApi.Controllers;

[ApiController]
[Route("api/audits")]
[Authorize]
public class AuditController(IAuditService auditService, IProgressEventBus progressEvents) : ControllerBase
{
    private int CurrentUserId => int.Parse(User.FindFirstValue(ClaimTypes.NameIdentifier)!);

    /// <summary>事后稽核列表：已归档（Completed）与已稽核驳回（AuditRejected）单据，仅 Finance/Admin</summary>
    [HttpGet("claims")]
    public async Task<ActionResult<ApiResult<List<AuditClaimDto>>>> Claims()
    {
        var list = await auditService.GetClaimsAsync(CurrentUserId);
        return Ok(ApiResult<List<AuditClaimDto>>.Ok(list));
    }

    /// <summary>提交事后稽核结论：通过（保留归档）或造假驳回（转终态 AuditRejected）</summary>
    [HttpPost("{claimId:int}")]
    public async Task<ActionResult<ApiResult<ClaimDetailDto>>> Submit(int claimId, SubmitAuditRequest request)
    {
        var result = await auditService.SubmitAuditAsync(CurrentUserId, claimId, request);
        progressEvents.Publish("audit", claimId);
        var msg = request.Result == DTOs.AuditResult.Passed
            ? "事后稽核通过，已追加审计留痕"
            : "已认定造假并驳回，单据转入已稽核驳回终态";
        return Ok(ApiResult<ClaimDetailDto>.Ok(result, msg));
    }
}
