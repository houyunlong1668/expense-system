namespace ExpenseApi.Models;

/// <summary>部门月度预算额度（已用额度由有效报销单实时聚合，避免冗余字段不一致）</summary>
public class DepartmentBudget
{
    public int Id { get; set; }
    public int DepartmentId { get; set; }
    public string BudgetMonth { get; set; } = string.Empty; // 格式 yyyy-MM
    public decimal BudgetAmount { get; set; }
    public DateTime CreatedAt { get; set; }

    public Department Department { get; set; } = null!;
}
