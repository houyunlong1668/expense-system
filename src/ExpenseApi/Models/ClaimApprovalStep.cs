namespace ExpenseApi.Models;

/// <summary>
/// 单据审批节点快照：提交/重提审批时按命中的规则模板生成并绑定审批轮次（Round）。
/// 审批流转只读取本快照，不实时依赖规则模板表，避免模板被修改/删除后在途单据走错节点或卡死。
/// </summary>
public class ClaimApprovalStep
{
    public int Id { get; set; }
    public int ClaimId { get; set; }
    public int Round { get; set; }             // 所属审批轮次（对应 ExpenseClaim.CurrentRound）
    public int StepNo { get; set; }            // 本轮内连续节点序号，生成快照时从 1 开始连续编号
    public UserRole ApproverRole { get; set; } // 该节点要求的审批角色
    public ApprovalNodeStatus NodeStatus { get; set; } = ApprovalNodeStatus.Pending;
    public int? ActedBy { get; set; }          // 实际审批人用户 ID（冗余记录便于展示，不设外键）
    public DateTime? ActedAt { get; set; }     // 审批处理时间

    public ExpenseClaim Claim { get; set; } = null!;
}
