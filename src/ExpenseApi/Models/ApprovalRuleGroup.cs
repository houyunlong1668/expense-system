namespace ExpenseApi.Models;

/// <summary>审批规则组：按报销金额区间匹配一条多级审批链</summary>
public class ApprovalRuleGroup
{
    public int Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public decimal MinAmount { get; set; }
    public decimal? MaxAmount { get; set; } // null 表示上不封顶
    public int Priority { get; set; }       // 多条命中时的优先顺序（小者优先）
    public bool IsEnabled { get; set; } = true;

    public ICollection<ApprovalRuleStep> Steps { get; set; } = new List<ApprovalRuleStep>();
}
