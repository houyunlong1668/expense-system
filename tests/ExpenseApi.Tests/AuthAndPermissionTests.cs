using System.Net;
using ExpenseApi.DTOs;
using Xunit;

namespace ExpenseApi.Tests;

[Collection("api")]
public class AuthAndPermissionTests(TestApp app) : IntegrationTestBase(app)
{
    [Fact]
    public async Task Login_Success_And_WrongPassword_ReturnsUnifiedMessage()
    {
        var res = await App.PostAsync<LoginResponse>("/api/auth/login", null, new { username = "employee", password = "123456" });
        Assert.Equal(HttpStatusCode.OK, res.Status);
        Assert.False(string.IsNullOrWhiteSpace(res.Data.Token));
        Assert.Equal("Employee", res.Data.User.Role);

        var bad = await App.PostAsync<LoginResponse>("/api/auth/login", null, new { username = "employee", password = "wrong-password" });
        Assert.Equal(HttpStatusCode.Unauthorized, bad.Status);
        Assert.Equal("用户名或密码错误", bad.Message);
    }

    [Fact]
    public async Task DisabledUser_OldToken_IsRejectedImmediately()
    {
        var employeeToken = await App.TokenAsync("employee");
        Assert.Equal(HttpStatusCode.OK, (await App.GetAsync<UserInfoDto>("/api/auth/me", employeeToken)).Status);

        var adminToken = await App.TokenAsync("admin");
        var users = await App.GetAsync<List<AdminUserDto>>("/api/admin/users", adminToken);
        Assert.Equal(HttpStatusCode.OK, users.Status);
        var employee = users.Data.Single(u => u.Username == "employee");

        var update = await App.PutAsync<AdminUserDto>($"/api/admin/users/{employee.Id}", adminToken, new
        {
            realName = employee.RealName,
            role = "Employee",
            departmentId = employee.DepartmentId,
            isActive = false
        });
        Assert.Equal(HttpStatusCode.OK, update.Status);
        Assert.False(update.Data.IsActive);

        var after = await App.GetAsync<UserInfoDto>("/api/auth/me", employeeToken);
        Assert.Equal(HttpStatusCode.Unauthorized, after.Status);
    }

    [Fact]
    public async Task Admin_CannotCreateBusinessClaim()
    {
        var adminToken = await App.TokenAsync("admin");
        var categoryId = App.CategoryIdsByCode["TRAFFIC"];

        var res = await App.PostAsync<ClaimDetailDto>("/api/claims/draft", adminToken, new
        {
            title = "管理员创建报销",
            categoryId,
            remark = "测试",
            items = new[] { BuildItem("ADMIN-001", 100m) }
        });

        Assert.Equal(HttpStatusCode.Forbidden, res.Status);
        Assert.Contains("管理员", res.Message);
    }

    [Fact]
    public async Task DataIsolation_CrossDepartmentAndCrossUser_CannotViewClaim()
    {
        var employeeToken = await App.TokenAsync("employee");
        var draft = await CreateDraftAsync(employeeToken, "数据隔离测试", 100m, "ISO-001");

        var marketMgrToken = await App.TokenAsync("market_mgr");
        var marketEmpToken = await App.TokenAsync("market_emp");
        var managerToken = await App.TokenAsync("manager");
        var financeToken = await App.TokenAsync("finance");
        var adminToken = await App.TokenAsync("admin");

        Assert.Equal(HttpStatusCode.Forbidden, (await App.GetAsync<ClaimDetailDto>($"/api/claims/{draft.Id}", marketMgrToken)).Status);
        Assert.Equal(HttpStatusCode.Forbidden, (await App.GetAsync<ClaimDetailDto>($"/api/claims/{draft.Id}", marketEmpToken)).Status);
        Assert.Equal(HttpStatusCode.OK, (await App.GetAsync<ClaimDetailDto>($"/api/claims/{draft.Id}", managerToken)).Status);
        Assert.Equal(HttpStatusCode.OK, (await App.GetAsync<ClaimDetailDto>($"/api/claims/{draft.Id}", financeToken)).Status);
        Assert.Equal(HttpStatusCode.OK, (await App.GetAsync<ClaimDetailDto>($"/api/claims/{draft.Id}", adminToken)).Status);
    }
}
