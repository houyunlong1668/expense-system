using System.Net;
using ExpenseApi.DTOs;
using Xunit;

namespace ExpenseApi.Tests;

[Collection("api")]
public class AdminTests(TestApp app) : IntegrationTestBase(app)
{
    [Fact]
    public async Task AdminAndReportEndpoints_EnforceRoleBoundaries()
    {
        var employeeToken = await App.TokenAsync("employee");
        var financeToken = await App.TokenAsync("finance");

        Assert.Equal(HttpStatusCode.Forbidden, (await App.GetAsync<List<ApprovalRuleGroupDto>>("/api/admin/rules", employeeToken)).Status);
        Assert.Equal(HttpStatusCode.Forbidden, (await App.GetAsync<List<AdminUserDto>>("/api/admin/users", employeeToken)).Status);
        Assert.Equal(HttpStatusCode.Forbidden, (await App.GetAsync<List<AdminCategoryDto>>("/api/admin/categories", employeeToken)).Status);
        Assert.Equal(HttpStatusCode.Forbidden, (await App.GetAsync<StatsOverviewDto>("/api/stats/overview", employeeToken)).Status);
        Assert.Equal(HttpStatusCode.Forbidden, (await App.GetAsync<BudgetOverviewDto>("/api/budgets", employeeToken)).Status);

        // 财务可读预算，但不可修改
        Assert.Equal(HttpStatusCode.OK, (await App.GetAsync<BudgetOverviewDto>("/api/budgets", financeToken)).Status);
        var financeMe = await MeAsync(financeToken);
        var putBudget = await App.PutAsync<DepartmentBudgetItemDto>(
            $"/api/budgets/{financeMe.DepartmentId}?month={CurrentMonth}", financeToken, new { budgetAmount = 1000m });
        Assert.Equal(HttpStatusCode.Forbidden, putBudget.Status);
    }

    [Fact]
    public async Task ApprovalRules_RejectOverlapAndInvalidRole_AllowDisabledDraftAndDelete()
    {
        var adminToken = await App.TokenAsync("admin");

        var overlap = await App.PostAsync<ApprovalRuleGroupDto>("/api/admin/rules", adminToken, new
        {
            name = "重叠规则",
            minAmount = 500m,
            maxAmount = 2000m,
            priority = 10,
            isEnabled = true,
            steps = new[] { new { stepNo = 1, approverRole = "DeptManager" } }
        });
        Assert.Equal(HttpStatusCode.BadRequest, overlap.Status);
        Assert.Contains("重叠", overlap.Message);

        var invalidRole = await App.PostAsync<ApprovalRuleGroupDto>("/api/admin/rules", adminToken, new
        {
            name = "非法角色规则",
            minAmount = 0m,
            maxAmount = 500m,
            priority = 10,
            isEnabled = false,
            steps = new[] { new { stepNo = 1, approverRole = "Employee" } }
        });
        Assert.Equal(HttpStatusCode.BadRequest, invalidRole.Status);
        Assert.Contains("审批角色仅允许", invalidRole.Message);

        // 停用规则允许与启用规则区间重叠（预配置）
        var disabled = await App.PostAsync<ApprovalRuleGroupDto>("/api/admin/rules", adminToken, new
        {
            name = "停用预配置规则",
            minAmount = 0m,
            maxAmount = 500m,
            priority = 10,
            isEnabled = false,
            steps = new[] { new { stepNo = 1, approverRole = "Leader" } }
        });
        Assert.Equal(HttpStatusCode.OK, disabled.Status);
        var step = Assert.Single(disabled.Data.Steps);
        Assert.Equal("Leader", step.ApproverRole);

        var deleted = await App.DeleteAsync<object>($"/api/admin/rules/{disabled.Data.Id}", adminToken);
        Assert.Equal(HttpStatusCode.OK, deleted.Status);
    }

    [Fact]
    public async Task AdminUsersAndCategories_Validation_AndDuplicateChecks()
    {
        var adminToken = await App.TokenAsync("admin");
        var employeeToken = await App.TokenAsync("employee");

        var users = await App.GetAsync<List<AdminUserDto>>("/api/admin/users", adminToken);
        Assert.Equal(HttpStatusCode.OK, users.Status);
        var admin = users.Data.Single(u => u.Username == "admin");

        // 当前管理员不能修改自己的角色/部门/启用状态
        var selfDemote = await App.PutAsync<AdminUserDto>($"/api/admin/users/{admin.Id}", adminToken, new
        {
            realName = admin.RealName,
            role = "Employee",
            departmentId = admin.DepartmentId,
            isActive = true
        });
        Assert.Equal(HttpStatusCode.BadRequest, selfDemote.Status);
        Assert.Contains("不能修改当前登录管理员自己", selfDemote.Message);

        var employeeDeptId = (await MeAsync(employeeToken)).DepartmentId;

        var createdUser = await App.PostAsync<AdminUserDto>("/api/admin/users", adminToken, new
        {
            username = "tst_user_1",
            realName = "测试用户",
            role = "Employee",
            departmentId = employeeDeptId,
            password = "abc12345"
        });
        Assert.Equal(HttpStatusCode.OK, createdUser.Status);
        Assert.Equal("tst_user_1", createdUser.Data.Username);

        var duplicateUser = await App.PostAsync<AdminUserDto>("/api/admin/users", adminToken, new
        {
            username = "tst_user_1",
            realName = "重复用户",
            role = "Employee",
            departmentId = employeeDeptId,
            password = "abc12345"
        });
        Assert.Equal(HttpStatusCode.Conflict, duplicateUser.Status);

        // 新账号可正常登录
        var newLogin = await App.PostAsync<LoginResponse>("/api/auth/login", null,
            new { username = "tst_user_1", password = "abc12345" });
        Assert.Equal(HttpStatusCode.OK, newLogin.Status);
        Assert.False(string.IsNullOrWhiteSpace(newLogin.Data.Token));

        // 科目编码去空格转大写 + 唯一约束 + 税率范围
        var category = await App.PostAsync<AdminCategoryDto>("/api/admin/categories", adminToken, new
        {
            code = " tst_cat ",
            name = "测试科目",
            defaultTaxRate = 0.06m,
            sortOrder = 99,
            isEnabled = true
        });
        Assert.Equal(HttpStatusCode.OK, category.Status);
        Assert.Equal("TST_CAT", category.Data.Code);

        var duplicateCategory = await App.PostAsync<AdminCategoryDto>("/api/admin/categories", adminToken, new
        {
            code = "tst_cat",
            name = "重复科目",
            defaultTaxRate = 0.06m,
            sortOrder = 100,
            isEnabled = true
        });
        Assert.Equal(HttpStatusCode.Conflict, duplicateCategory.Status);

        var badTaxRate = await App.PostAsync<AdminCategoryDto>("/api/admin/categories", adminToken, new
        {
            code = "TST_TAX",
            name = "超限税率",
            defaultTaxRate = 1.5m,
            sortOrder = 100,
            isEnabled = true
        });
        Assert.Equal(HttpStatusCode.BadRequest, badTaxRate.Status);
    }

    [Fact]
    public async Task ResetPassword_InvalidatesOldToken_Immediately()
    {
        var adminToken = await App.TokenAsync("admin");
        var employeeDeptId = (await MeAsync(await App.TokenAsync("employee"))).DepartmentId;

        var created = await App.PostAsync<AdminUserDto>("/api/admin/users", adminToken, new
        {
            username = "tst_reset_user",
            realName = "重置密码测试",
            role = "Employee",
            departmentId = employeeDeptId,
            password = "oldpass123"
        });
        Assert.Equal(HttpStatusCode.OK, created.Status);

        var login = await App.PostAsync<LoginResponse>("/api/auth/login", null,
            new { username = "tst_reset_user", password = "oldpass123" });
        Assert.Equal(HttpStatusCode.OK, login.Status);
        var oldToken = login.Data.Token;

        // 重置前旧 Token 可用
        Assert.Equal(HttpStatusCode.OK, (await App.GetAsync<UserInfoDto>("/api/auth/me", oldToken)).Status);

        var reset = await App.PostAsync<object>(
            $"/api/admin/users/{created.Data.Id}/reset-password", adminToken, new { newPassword = "newpass456" });
        Assert.Equal(HttpStatusCode.OK, reset.Status);

        // 重置后旧 Token 立即 401，旧密码不能登录，新密码可以登录
        Assert.Equal(HttpStatusCode.Unauthorized, (await App.GetAsync<UserInfoDto>("/api/auth/me", oldToken)).Status);
        var oldLogin = await App.PostAsync<LoginResponse>("/api/auth/login", null,
            new { username = "tst_reset_user", password = "oldpass123" });
        Assert.Equal(HttpStatusCode.Unauthorized, oldLogin.Status);
        var newLogin = await App.PostAsync<LoginResponse>("/api/auth/login", null,
            new { username = "tst_reset_user", password = "newpass456" });
        Assert.Equal(HttpStatusCode.OK, newLogin.Status);
        Assert.Equal(HttpStatusCode.OK, (await App.GetAsync<UserInfoDto>("/api/auth/me", newLogin.Data.Token)).Status);
    }
}
