namespace ExpenseApi.Models;

/// <summary>审批规则步骤：规则组内第几级、由哪个角色审批</summary>
public class ApprovalRuleStep
{
    public int Id { get; set; }
    public int RuleGroupId { get; set; }
    public int StepNo { get; set; }
    public UserRole ApproverRole { get; set; }

    public ApprovalRuleGroup RuleGroup { get; set; } = null!;
}
