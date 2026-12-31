namespace ExpenseApi.Models;

public class User
{
    public int Id { get; set; }
    public string Username { get; set; } = string.Empty;
    public string PasswordHash { get; set; } = string.Empty;
    /// <summary>令牌版本：写入 JWT；重置密码时自增，使已签发的旧 Token 在下一次请求立即失效</summary>
    public int TokenVersion { get; set; }
    public string RealName { get; set; } = string.Empty;
    public UserRole Role { get; set; }
    public int DepartmentId { get; set; }
    public bool IsActive { get; set; } = true;
    public DateTime CreatedAt { get; set; }

    public Department Department { get; set; } = null!;
    public ICollection<ExpenseClaim> Claims { get; set; } = new List<ExpenseClaim>();
}
