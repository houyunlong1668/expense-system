using System.ComponentModel.DataAnnotations;

namespace ExpenseApi.DTOs;

public record ClaimItemRequest(
    [param: Required(ErrorMessage = "发票号码不能为空")]
    [param: StringLength(50)] string InvoiceNo,
    DateTime InvoiceDate,
    int CategoryId,
    [param: Range(0.01, 999999999, ErrorMessage = "明细金额必须大于 0")] decimal Amount,
    [param: Range(0, 1, ErrorMessage = "税率须在 0 到 1 之间")] decimal TaxRate,
    [param: StringLength(200)] string? Description
);

public record CreateDraftRequest(
    [param: Required(ErrorMessage = "报销事由标题不能为空")]
    [param: StringLength(100)] string Title,
    [param: Range(1, int.MaxValue, ErrorMessage = "请选择主费用科目")] int CategoryId,
    [param: StringLength(500)] string? Remark,
    [param: Required]
    [param: MinLength(1, ErrorMessage = "报销明细至少填写一条发票记录")]
    [param: MaxLength(50, ErrorMessage = "单张报销单明细不能超过 50 行")] List<ClaimItemRequest> Items
);

public record ClaimSummaryDto(
    int Id,
    string ClaimNo,
    string Title,
    decimal TotalAmount,
    decimal TotalTaxAmount,
    string Status,
    string StatusLabel,
    int CurrentStep,
    int CurrentRound,
    string ApplicantName,
    string DepartmentName,
    string CategoryName,
    int ItemCount,
    DateTime CreatedAt,
    DateTime? SubmittedAt
);

public record UpdateClaimRequest(
    [param: Required(ErrorMessage = "报销事由标题不能为空")]
    [param: StringLength(100)] string Title,
    [param: Range(1, int.MaxValue, ErrorMessage = "请选择主费用科目")] int CategoryId,
    [param: StringLength(500)] string? Remark,
    [param: Required(ErrorMessage = "报销明细不能为空")]
    [param: MinLength(1, ErrorMessage = "报销明细至少填写一条发票记录")]
    [param: MaxLength(50, ErrorMessage = "单张报销单明细不能超过 50 行")] List<ClaimItemRequest> Items,
    [param: Range(1, int.MaxValue, ErrorMessage = "单据版本号无效")] int Version
);

public record CheckInvoiceRequest(
    [param: Required(ErrorMessage = "请提供待检查的发票号码")]
    [param: MaxLength(50, ErrorMessage = "单次最多检查 50 个发票号码")] List<string> InvoiceNos
);

public record ClaimItemDetailDto(
    int Id,
    string InvoiceNo,
    DateTime InvoiceDate,
    int CategoryId,
    string CategoryName,
    decimal Amount,
    decimal TaxRate,
    decimal TaxAmount,
    string Description
);

public record AttachmentInfoDto(
    int Id,
    string OriginalFileName,
    string ContentType,
    long FileSize,
    DateTime UploadedAt
);

public record ClaimApprovalStepDto(
    int StepNo,
    string ApproverRole,
    string ApproverRoleLabel,
    string NodeStatus,
    string NodeStatusLabel,
    int? ActedBy,
    DateTime? ActedAt
);

public record ApprovalRecordInfoDto(
    int Id,
    int Round,
    int StepNo,
    string ApproverName,
    string ApproverRole,
    string ApproverRoleLabel,
    string Action,
    string ActionLabel,
    string Comment,
    DateTime CreatedAt
);

public record ClaimDetailDto(
    int Id,
    string ClaimNo,
    string Title,
    decimal TotalAmount,
    decimal TotalTaxAmount,
    string Status,
    string StatusLabel,
    int CurrentStep,
    int CurrentRound,
    int UserId,
    string ApplicantName,
    int DepartmentId,
    string DepartmentName,
    int CategoryId,
    string CategoryName,
    string? Remark,
    string? BudgetMonth,
    string? CurrentApproverRole,
    string? CurrentApproverRoleLabel,
    int Version,
    DateTime CreatedAt,
    DateTime UpdatedAt,
    DateTime? SubmittedAt,
    DateTime? CompletedAt,
    List<ClaimItemDetailDto> Items,
    List<AttachmentInfoDto> Attachments,
    List<ClaimApprovalStepDto> ApprovalSteps,
    List<ApprovalRecordInfoDto> ApprovalRecords
);

public record InvoiceConflictDto(string InvoiceNo, int ActiveClaimCount);

public record DictItemDto(int Id, string Code, string Name, decimal DefaultTaxRate = 0);
