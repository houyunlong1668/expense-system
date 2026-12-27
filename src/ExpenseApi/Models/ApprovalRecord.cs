namespace ExpenseApi.Models;

/// <summary>审批记录：不可篡改的审批审计流水</summary>
public class ApprovalRecord
{
    public int Id { get; set; }
    public int ClaimId { get; set; }
    public int Round { get; set; }         // 审批轮次
    public int StepNo { get; set; }        // 第几级审批
    public int ApproverId { get; set; }
    public UserRole ApproverRole { get; set; }
    public ApprovalActionType Action { get; set; }
    public string Comment { get; set; } = string.Empty;
    public DateTime CreatedAt { get; set; }

    public ExpenseClaim Claim { get; set; } = null!;
    public User Approver { get; set; } = null!;
}
