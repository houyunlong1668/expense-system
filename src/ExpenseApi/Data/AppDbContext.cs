using ExpenseApi.Models;
using Microsoft.EntityFrameworkCore;

namespace ExpenseApi.Data;

public class AppDbContext(DbContextOptions<AppDbContext> options) : DbContext(options)
{
    public DbSet<User> Users => Set<User>();
    public DbSet<Department> Departments => Set<Department>();
    public DbSet<ExpenseCategory> ExpenseCategories => Set<ExpenseCategory>();
    public DbSet<ExpenseClaim> ExpenseClaims => Set<ExpenseClaim>();
    public DbSet<ExpenseItem> ExpenseItems => Set<ExpenseItem>();
    public DbSet<Attachment> Attachments => Set<Attachment>();
    public DbSet<ApprovalRuleGroup> ApprovalRuleGroups => Set<ApprovalRuleGroup>();
    public DbSet<ApprovalRuleStep> ApprovalRuleSteps => Set<ApprovalRuleStep>();
    public DbSet<ApprovalRecord> ApprovalRecords => Set<ApprovalRecord>();
    public DbSet<ClaimApprovalStep> ClaimApprovalSteps => Set<ClaimApprovalStep>();
    public DbSet<DepartmentBudget> DepartmentBudgets => Set<DepartmentBudget>();
    public DbSet<Notification> Notifications => Set<Notification>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);

        // 全局约定：所有金额字段统一 DECIMAL(18,2)，防止浮点精度丢失
        foreach (var entityType in modelBuilder.Model.GetEntityTypes())
        {
            foreach (var property in entityType.GetProperties())
            {
                if (property.ClrType == typeof(decimal) || property.ClrType == typeof(decimal?))
                {
                    property.SetPrecision(18);
                    property.SetScale(2);
                }
            }
        }

        modelBuilder.Entity<User>(b =>
        {
            b.Property(x => x.Username).HasMaxLength(50);
            b.Property(x => x.RealName).HasMaxLength(50);
            b.Property(x => x.PasswordHash).HasMaxLength(256);
            b.Property(x => x.Role).HasConversion<string>().HasMaxLength(30);
            b.HasIndex(x => x.Username).IsUnique();
            b.HasOne(x => x.Department).WithMany(d => d.Users).HasForeignKey(x => x.DepartmentId).OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<Department>(b =>
        {
            b.Property(x => x.Name).HasMaxLength(50);
            b.Property(x => x.Code).HasMaxLength(20);
            b.HasIndex(x => x.Code).IsUnique();
        });

        modelBuilder.Entity<ExpenseCategory>(b =>
        {
            b.Property(x => x.Name).HasMaxLength(50);
            b.Property(x => x.Code).HasMaxLength(20);
            b.Property(x => x.DefaultTaxRate).HasPrecision(5, 4);
            b.HasIndex(x => x.Code).IsUnique();
        });

        modelBuilder.Entity<ExpenseClaim>(b =>
        {
            b.Property(x => x.ClaimNo).HasMaxLength(32);
            b.Property(x => x.Title).HasMaxLength(100);
            b.Property(x => x.Remark).HasMaxLength(500);
            b.Property(x => x.Status).HasConversion<string>().HasMaxLength(30);
            b.Property(x => x.BudgetMonth).HasMaxLength(7);
            b.Property(x => x.CurrentApproverRole).HasConversion<string>().HasMaxLength(30);
            b.Property(x => x.Version).IsConcurrencyToken();
            b.HasIndex(x => x.ClaimNo).IsUnique();
            b.HasIndex(x => new { x.DepartmentId, x.Status }); // 部门待办/预算统计常用查询
            b.HasIndex(x => new { x.DepartmentId, x.BudgetMonth, x.Status }); // 部门月度预算实时 SUM 占用
            b.HasIndex(x => new { x.Status, x.CurrentApproverRole }); // 审批待办列表按状态与当前节点角色过滤
            b.HasIndex(x => x.UserId);
            b.HasOne(x => x.Applicant).WithMany(u => u.Claims).HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Restrict);
            b.HasOne(x => x.Department).WithMany().HasForeignKey(x => x.DepartmentId).OnDelete(DeleteBehavior.Restrict);
            b.HasOne(x => x.Category).WithMany(c => c.Claims).HasForeignKey(x => x.CategoryId).OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<ExpenseItem>(b =>
        {
            b.Property(x => x.InvoiceNo).HasMaxLength(50);
            b.Property(x => x.Description).HasMaxLength(200);
            b.Property(x => x.TaxRate).HasPrecision(5, 4);
            b.HasIndex(x => x.InvoiceNo); // 发票号查重索引
            b.HasOne(x => x.Claim).WithMany(c => c.Items).HasForeignKey(x => x.ClaimId).OnDelete(DeleteBehavior.Cascade);
            b.HasOne(x => x.Category).WithMany().HasForeignKey(x => x.CategoryId).OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<Attachment>(b =>
        {
            b.Property(x => x.OriginalFileName).HasMaxLength(255);
            b.Property(x => x.FilePath).HasMaxLength(500);
            b.Property(x => x.ContentType).HasMaxLength(100);
            b.HasOne(x => x.Claim).WithMany(c => c.Attachments).HasForeignKey(x => x.ClaimId).OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<ApprovalRuleGroup>(b =>
        {
            b.Property(x => x.Name).HasMaxLength(100);
        });

        modelBuilder.Entity<ApprovalRuleStep>(b =>
        {
            b.Property(x => x.ApproverRole).HasConversion<string>().HasMaxLength(30);
            b.HasIndex(x => new { x.RuleGroupId, x.StepNo }).IsUnique();
            b.HasOne(x => x.RuleGroup).WithMany(g => g.Steps).HasForeignKey(x => x.RuleGroupId).OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<ApprovalRecord>(b =>
        {
            b.Property(x => x.ApproverRole).HasConversion<string>().HasMaxLength(30);
            b.Property(x => x.Action).HasConversion<string>().HasMaxLength(20);
            b.Property(x => x.Comment).HasMaxLength(500);
            // 数据库级兜底：同一单据同一轮次的同一节点最多一条审批记录，杜绝并发重复审批落库
            b.HasIndex(x => new { x.ClaimId, x.Round, x.StepNo }).IsUnique();
            b.HasOne(x => x.Claim).WithMany(c => c.ApprovalRecords).HasForeignKey(x => x.ClaimId).OnDelete(DeleteBehavior.Restrict);
            b.HasOne(x => x.Approver).WithMany().HasForeignKey(x => x.ApproverId).OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<ClaimApprovalStep>(b =>
        {
            b.Property(x => x.ApproverRole).HasConversion<string>().HasMaxLength(30);
            b.Property(x => x.NodeStatus).HasConversion<string>().HasMaxLength(20);
            b.HasIndex(x => new { x.ClaimId, x.Round, x.StepNo }).IsUnique();
            b.HasOne(x => x.Claim).WithMany(c => c.ApprovalSteps).HasForeignKey(x => x.ClaimId).OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<DepartmentBudget>(b =>
        {
            b.Property(x => x.BudgetMonth).HasMaxLength(7);
            b.HasIndex(x => new { x.DepartmentId, x.BudgetMonth }).IsUnique();
            b.HasOne(x => x.Department).WithMany(d => d.Budgets).HasForeignKey(x => x.DepartmentId).OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<Notification>(b =>
        {
            b.Property(x => x.Title).HasMaxLength(100);
            b.Property(x => x.Content).HasMaxLength(500);
            b.HasOne(x => x.User).WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Cascade);
        });
    }
}
