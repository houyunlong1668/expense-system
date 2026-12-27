namespace ExpenseApi.Models;

/// <summary>报销明细（发票子表）：一张报销单对应多条发票明细</summary>
public class ExpenseItem
{
    public int Id { get; set; }
    public int ClaimId { get; set; }
    public string InvoiceNo { get; set; } = string.Empty;
    public DateTime InvoiceDate { get; set; }
    public int CategoryId { get; set; }
    public decimal Amount { get; set; }      // 含税金额
    public decimal TaxRate { get; set; }     // 税率
    public decimal TaxAmount { get; set; }   // 税额 = 含税金额 - 含税金额/(1+税率)
    public string Description { get; set; } = string.Empty;

    public ExpenseClaim Claim { get; set; } = null!;
    public ExpenseCategory Category { get; set; } = null!;
}
