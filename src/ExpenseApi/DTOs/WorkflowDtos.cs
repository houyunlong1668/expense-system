using System.ComponentModel.DataAnnotations;
using ExpenseApi.Models;

namespace ExpenseApi.DTOs;

public record ReviewClaimRequest(
    [param: Required(ErrorMessage = "审批动作不能为空")]
    ApprovalActionType Action,
    [param: StringLength(500, ErrorMessage = "审批意见不能超过 500 字")] string? Comment,
    [param: Range(1, int.MaxValue, ErrorMessage = "单据版本号无效")] int Version
);

public record ConfirmPaymentRequest(
    [param: Range(1, int.MaxValue, ErrorMessage = "单据版本号无效")] int Version
);

public record RejectPaymentRequest(
    [param: Required(ErrorMessage = "拒绝打款原因不能为空")]
    [param: StringLength(500, MinimumLength = 1, ErrorMessage = "拒绝打款原因需在 1~500 字之间")]
    string Comment,
    [param: Range(1, int.MaxValue, ErrorMessage = "单据版本号无效")] int Version
);

public record ApprovalHistoryItemDto(
    int Id,
    int ClaimId,
    string ClaimNo,
    string Title,
    string ApplicantName,
    string DepartmentName,
    decimal TotalAmount,
    string ClaimStatus,
    string ClaimStatusLabel,
    int Round,
    int StepNo,
    string ApproverRole,
    string ApproverRoleLabel,
    string Action,
    string ActionLabel,
    string Comment,
    DateTime CreatedAt
);

public record NotificationDto(
    int Id,
    string Title,
    string Content,
    int? RelatedClaimId,
    bool IsRead,
    DateTime CreatedAt
);

public record NotificationListDto(List<NotificationDto> Items, int UnreadCount);
