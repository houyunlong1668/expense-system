using System.ComponentModel.DataAnnotations;

namespace ExpenseApi.DTOs;

public enum AuditResult
{
    Passed = 0,
    Rejected = 1
}

public record SubmitAuditRequest(
    [param: Required(ErrorMessage = "稽核结论不能为空")]
    AuditResult? Result,
    [param: StringLength(500, ErrorMessage = "稽核意见不能超过 500 字")]
    string? Comment,
    [param: Range(1, int.MaxValue, ErrorMessage = "单据版本号无效")]
    int Version
);

public record AuditClaimDto(
    int Id,
    string ClaimNo,
    string Title,
    string ApplicantName,
    string DepartmentName,
    decimal TotalAmount,
    string ClaimStatus,
    string ClaimStatusLabel,
    string? BudgetMonth,
    DateTime? SubmittedAt,
    DateTime? CompletedAt,
    DateTime UpdatedAt,
    int Version,
    string AuditStatus,
    string AuditStatusLabel,
    string? AuditComment,
    DateTime? AuditedAt,
    string? AuditorName
);
