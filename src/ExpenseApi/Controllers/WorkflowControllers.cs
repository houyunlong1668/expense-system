using System.Security.Claims;
using ExpenseApi.Common;
using ExpenseApi.DTOs;
using ExpenseApi.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace ExpenseApi.Controllers;

[ApiController]
[Route("api/approvals")]
[Authorize]
public class ApprovalsController(IApprovalService approvalService, IProgressEventBus progressEvents) : ControllerBase
{
    private int CurrentUserId => int.Parse(User.FindFirstValue(ClaimTypes.NameIdentifier)!);

    [HttpGet("todo")]
    public async Task<ActionResult<ApiResult<List<ClaimSummaryDto>>>> Todo()
    {
        var list = await approvalService.GetTodoAsync(CurrentUserId);
        return Ok(ApiResult<List<ClaimSummaryDto>>.Ok(list));
    }

    [HttpGet("history")]
    public async Task<ActionResult<ApiResult<List<ApprovalHistoryItemDto>>>> History()
    {
        var list = await approvalService.GetHistoryAsync(CurrentUserId);
        return Ok(ApiResult<List<ApprovalHistoryItemDto>>.Ok(list));
    }

    [HttpPost("{claimId:int}")]
    public async Task<ActionResult<ApiResult<ClaimDetailDto>>> Review(int claimId, ReviewClaimRequest request)
    {
        var result = await approvalService.ReviewAsync(CurrentUserId, claimId, request);
        progressEvents.Publish("approval", claimId);
        var msg = request.Action == Models.ApprovalActionType.Approved ? "审批通过成功" : "已驳回该报销单";
        return Ok(ApiResult<ClaimDetailDto>.Ok(result, msg));
    }
}

[ApiController]
[Route("api/finance")]
[Authorize]
public class FinanceController(IFinanceService financeService, IProgressEventBus progressEvents) : ControllerBase
{
    private int CurrentUserId => int.Parse(User.FindFirstValue(ClaimTypes.NameIdentifier)!);

    [HttpGet("payments")]
    public async Task<ActionResult<ApiResult<List<ClaimSummaryDto>>>> Payments()
    {
        var list = await financeService.GetPendingPaymentsAsync(CurrentUserId);
        return Ok(ApiResult<List<ClaimSummaryDto>>.Ok(list));
    }

    [HttpPost("payments/{id:int}/confirm")]
    public async Task<ActionResult<ApiResult<ClaimDetailDto>>> ConfirmPayment(int id, ConfirmPaymentRequest request)
    {
        var result = await financeService.ConfirmPaymentAsync(CurrentUserId, id, request);
        progressEvents.Publish("payment", id);
        return Ok(ApiResult<ClaimDetailDto>.Ok(result, "确认打款成功，单据已完成归档"));
    }

    /// <summary>财务打款复核拒绝：退回申请人修改（Rejected），释放预算与发票占用</summary>
    [HttpPost("payments/{id:int}/reject")]
    public async Task<ActionResult<ApiResult<ClaimDetailDto>>> RejectPayment(int id, RejectPaymentRequest request)
    {
        var result = await financeService.RejectPaymentAsync(CurrentUserId, id, request);
        progressEvents.Publish("reject-payment", id);
        return Ok(ApiResult<ClaimDetailDto>.Ok(result, "已拒绝打款，单据退回申请人修改"));
    }
}

[ApiController]
[Route("api")]
[Authorize]
public class AttachmentsController(IAttachmentService attachmentService) : ControllerBase
{
    private int CurrentUserId => int.Parse(User.FindFirstValue(ClaimTypes.NameIdentifier)!);

    [HttpPost("claims/{claimId:int}/attachments")]
    [RequestSizeLimit(20 * 1024 * 1024)]
    [Consumes("multipart/form-data")]
    public async Task<ActionResult<ApiResult<AttachmentInfoDto>>> Upload(int claimId, IFormFile file, [FromForm] int version)
    {
        var result = await attachmentService.UploadAsync(CurrentUserId, claimId, file, version);
        return Ok(ApiResult<AttachmentInfoDto>.Ok(result, "附件上传成功"));
    }

    [HttpGet("attachments/{attachmentId:int}/download")]
    public async Task<IActionResult> Download(int attachmentId)
    {
        var (fullPath, contentType, fileName) = await attachmentService.GetDownloadInfoAsync(CurrentUserId, attachmentId);
        return PhysicalFile(fullPath, contentType, fileName, enableRangeProcessing: true);
    }

    [HttpDelete("attachments/{attachmentId:int}")]
    public async Task<ActionResult<ApiResult>> Delete(int attachmentId, [FromQuery] int version)
    {
        await attachmentService.DeleteAsync(CurrentUserId, attachmentId, version);
        return Ok(ApiResult.Ok("附件已删除"));
    }
}

[ApiController]
[Route("api/notifications")]
[Authorize]
public class NotificationsController(INotificationService notificationService, IProgressEventBus progressEvents) : ControllerBase
{
    private int CurrentUserId => int.Parse(User.FindFirstValue(ClaimTypes.NameIdentifier)!);

    [HttpGet("my")]
    public async Task<ActionResult<ApiResult<NotificationListDto>>> My()
    {
        var result = await notificationService.GetMyAsync(CurrentUserId);
        return Ok(ApiResult<NotificationListDto>.Ok(result));
    }

    [HttpPost("{id:int}/read")]
    public async Task<ActionResult<ApiResult>> MarkRead(int id)
    {
        await notificationService.MarkReadAsync(CurrentUserId, id);
        progressEvents.Publish("notifications");
        return Ok(ApiResult.Ok("已标记为已读"));
    }

    [HttpPost("read-all")]
    public async Task<ActionResult<ApiResult>> MarkAllRead()
    {
        await notificationService.MarkAllReadAsync(CurrentUserId);
        progressEvents.Publish("notifications");
        return Ok(ApiResult.Ok("已全部标记为已读"));
    }
}
