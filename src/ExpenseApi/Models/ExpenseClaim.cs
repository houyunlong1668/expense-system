namespace ExpenseApi.Models;

/// <summary>报销主表：记录单据头信息、总金额与流程状态</summary>
public class ExpenseClaim
{
    public int Id { get; set; }
    public string ClaimNo { get; set; } = string.Empty;
    public string Title { get; set; } = string.Empty;

    public int UserId { get; set; }        // 申请人
    public int DepartmentId { get; set; }  // 归属部门（数据隔离维度）
    public int CategoryId { get; set; }    // 主费用科目

    public decimal TotalAmount { get; set; }     // 报销总额（由明细汇总）
    public decimal TotalTaxAmount { get; set; }  // 税额合计（由明细汇总）

    public ClaimStatus Status { get; set; } = ClaimStatus.Draft;
    public int CurrentStep { get; set; }   // 当前审批节点序号（0 表示尚未进入审批；驳回/撤回时保留在被卡节点号便于追溯）
    public int CurrentRound { get; set; } = 1; // 审批轮次（首次提交为 1，驳回/撤回后重新提交 +1）

    public string? BudgetMonth { get; set; } // 本次提交占用的预算月份（yyyy-MM），每次提交/重提时锁定为提交当月
    public int? RuleGroupId { get; set; }    // 提交时命中的规则模板 ID（仅追溯用，不设外键，模板删改不影响在途单据）
    public UserRole? CurrentApproverRole { get; set; } // 当前待审节点角色（仅 PendingApproval 有值，其余状态为 null）
    public int Version { get; set; } = 1;   // 乐观并发令牌（业务层每次修改手动 +1，EF 更新带 WHERE Version = 旧值）

    public string? Remark { get; set; }
    public DateTime? SubmittedAt { get; set; }
    public DateTime? CompletedAt { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTime UpdatedAt { get; set; }

    public User Applicant { get; set; } = null!;
    public Department Department { get; set; } = null!;
    public ExpenseCategory Category { get; set; } = null!;
    public ICollection<ExpenseItem> Items { get; set; } = new List<ExpenseItem>();
    public ICollection<Attachment> Attachments { get; set; } = new List<Attachment>();
    public ICollection<ApprovalRecord> ApprovalRecords { get; set; } = new List<ApprovalRecord>();
    public ICollection<ClaimApprovalStep> ApprovalSteps { get; set; } = new List<ClaimApprovalStep>();
}
