namespace ExpenseApi.Models;

/// <summary>费用科目字典（差旅费、办公费、业务招待费等）</summary>
public class ExpenseCategory
{
    public int Id { get; set; }
    public string Code { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public decimal DefaultTaxRate { get; set; } // 默认增值税率，如 0.06
    public bool IsEnabled { get; set; } = true;
    public int SortOrder { get; set; }

    public ICollection<ExpenseClaim> Claims { get; set; } = new List<ExpenseClaim>();
}
