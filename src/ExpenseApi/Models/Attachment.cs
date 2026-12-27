namespace ExpenseApi.Models;

public class Attachment
{
    public int Id { get; set; }
    public int ClaimId { get; set; }
    public string OriginalFileName { get; set; } = string.Empty;
    public string FilePath { get; set; } = string.Empty; // 相对存储路径
    public string ContentType { get; set; } = string.Empty;
    public long FileSize { get; set; }
    public int UploadedBy { get; set; }
    public DateTime UploadedAt { get; set; }

    public ExpenseClaim Claim { get; set; } = null!;
}
