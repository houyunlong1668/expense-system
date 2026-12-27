using ExpenseApi.Models;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace ExpenseApi.Data;

public static class DbSeeder
{
    public static async Task SeedAsync(AppDbContext db)
    {
        await db.Database.MigrateAsync();
        if (await db.Departments.AnyAsync()) return; // 已有数据则不重复初始化

        var now = DateTime.Now;
        var departments = new List<Department>
        {
            new() { Code = "D01", Name = "综合管理部", CreatedAt = now },
            new() { Code = "D02", Name = "研发部", CreatedAt = now },
            new() { Code = "D03", Name = "财务部", CreatedAt = now },
            new() { Code = "D04", Name = "市场部", CreatedAt = now }
        };
        db.Departments.AddRange(departments);
        await db.SaveChangesAsync();

        Department Dept(string code) => departments.First(d => d.Code == code);

        var users = new List<User>
        {
            CreateUser("admin", "系统管理员", UserRole.Admin, Dept("D01").Id),
            CreateUser("leader", "赵总(分管领导)", UserRole.Leader, Dept("D01").Id),
            CreateUser("finance", "钱会计", UserRole.Finance, Dept("D03").Id),
            CreateUser("manager", "孙经理(研发)", UserRole.DeptManager, Dept("D02").Id),
            CreateUser("employee", "李小明", UserRole.Employee, Dept("D02").Id),
            CreateUser("market_mgr", "周经理(市场)", UserRole.DeptManager, Dept("D04").Id),
            CreateUser("market_emp", "吴小芳", UserRole.Employee, Dept("D04").Id),
            // 研发部第二主管：用于演示“部门主管本人也可提交报销”且仍满足禁止自审（由另一主管审批）
            CreateUser("manager2", "李经理(研发副主管)", UserRole.DeptManager, Dept("D02").Id)
        };
        db.Users.AddRange(users);

        db.ExpenseCategories.AddRange(
            new ExpenseCategory { Code = "TRAVEL", Name = "差旅费", DefaultTaxRate = 0.09m, SortOrder = 1 },
            new ExpenseCategory { Code = "OFFICE", Name = "办公费", DefaultTaxRate = 0.13m, SortOrder = 2 },
            new ExpenseCategory { Code = "ENTERTAIN", Name = "业务招待费", DefaultTaxRate = 0.06m, SortOrder = 3 },
            new ExpenseCategory { Code = "TRAFFIC", Name = "市内交通费", DefaultTaxRate = 0.03m, SortOrder = 4 },
            new ExpenseCategory { Code = "TRAIN", Name = "培训费", DefaultTaxRate = 0.06m, SortOrder = 5 },
            new ExpenseCategory { Code = "PHONE", Name = "通讯费", DefaultTaxRate = 0.09m, SortOrder = 6 }
        );

        // 规则区间约定：[MinAmount, MaxAmount)，左闭右开，清晰无重叠
        db.ApprovalRuleGroups.AddRange(
            new ApprovalRuleGroup
            {
                Name = "常规报销（1000元以下）", MinAmount = 0m, MaxAmount = 1000m, Priority = 1,
                Steps = new List<ApprovalRuleStep>
                {
                    new() { StepNo = 1, ApproverRole = UserRole.DeptManager }
                }
            },
            new ApprovalRuleGroup
            {
                Name = "一般报销（1000元至1万元）", MinAmount = 1000m, MaxAmount = 10000m, Priority = 2,
                Steps = new List<ApprovalRuleStep>
                {
                    new() { StepNo = 1, ApproverRole = UserRole.DeptManager },
                    new() { StepNo = 2, ApproverRole = UserRole.Finance }
                }
            },
            new ApprovalRuleGroup
            {
                Name = "大额报销（1万元及以上）", MinAmount = 10000m, MaxAmount = null, Priority = 3,
                Steps = new List<ApprovalRuleStep>
                {
                    new() { StepNo = 1, ApproverRole = UserRole.DeptManager },
                    new() { StepNo = 2, ApproverRole = UserRole.Finance },
                    new() { StepNo = 3, ApproverRole = UserRole.Leader }
                }
            }
        );

        // 预置当月和下月的部门预算，避免跨月演示时提示未设置预算
        var months = new[] { now.ToString("yyyy-MM"), now.AddMonths(1).ToString("yyyy-MM") };
        foreach (var month in months)
        {
            foreach (var dept in departments)
            {
                db.DepartmentBudgets.Add(new DepartmentBudget
                {
                    DepartmentId = dept.Id,
                    BudgetMonth = month,
                    BudgetAmount = 50000m,
                    CreatedAt = now
                });
            }
        }

        await db.SaveChangesAsync();
    }

    private static User CreateUser(string username, string realName, UserRole role, int deptId)
    {
        var user = new User
        {
            Username = username,
            RealName = realName,
            Role = role,
            DepartmentId = deptId,
            IsActive = true,
            CreatedAt = DateTime.Now
        };
        // 使用 ASP.NET Core 内置 PBKDF2 密码哈希器，种子账号统一初始密码 123456
        user.PasswordHash = new PasswordHasher<User>().HashPassword(user, "123456");
        return user;
    }
}
