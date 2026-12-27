namespace ExpenseApi.DTOs;

public record DashboardCountsDto(
    int Total,
    int Draft,
    int PendingApproval,
    int PendingPayment,
    int Completed,
    int Rejected,
    int Withdrawn,
    int Cancelled,
    int AuditRejected,
    int MyPendingApproval,
    int MyPendingPayment,
    int MyEditableCount
);

public record DashboardPromptDto(
    string Key,
    string Title,
    string Description,
    string ActionText,
    string TargetPath,
    string Tone,
    int Count
);

public record DashboardStepDto(
    int StepNo,
    string ApproverRole,
    string ApproverRoleLabel,
    string NodeStatus,
    string NodeStatusLabel,
    DateTime? ActedAt
);

public record DashboardClaimProgressDto(
    int Id,
    string ClaimNo,
    string Title,
    string ApplicantName,
    string DepartmentName,
    decimal TotalAmount,
    string Status,
    string StatusLabel,
    int CurrentRound,
    int CurrentStep,
    int TotalSteps,
    string? CurrentApproverRole,
    string? CurrentApproverRoleLabel,
    string ProgressHint,
    bool Actionable,
    string? ActionText,
    DateTime? SubmittedAt,
    DateTime UpdatedAt,
    List<DashboardStepDto> ApprovalSteps
);

public record DashboardNoticeDto(
    int Id,
    string Title,
    string Content,
    int? RelatedClaimId,
    bool IsRead,
    DateTime CreatedAt
);

public record DashboardOverviewDto(
    string Role,
    string RoleLabel,
    string ScopeLabel,
    string Greeting,
    int TodoCount,
    string TodoLabel,
    string TodoHint,
    DashboardCountsDto Counts,
    decimal PendingAmount,
    decimal CompletedAmount,
    decimal ReturnedAmount,
    List<DashboardPromptDto> Prompts,
    List<DashboardClaimProgressDto> Claims,
    List<DashboardNoticeDto> Notices,
    int UnreadCount,
    DateTime ServerTime
);
