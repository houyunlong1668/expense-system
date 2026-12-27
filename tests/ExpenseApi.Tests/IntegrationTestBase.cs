using System.Net;
using ExpenseApi.DTOs;
using Xunit;

namespace ExpenseApi.Tests;

/// <summary>所有集成测试的基类：每个测试开始前重置测试库到种子基线，并提供常用业务动作封装。</summary>
public abstract class IntegrationTestBase(TestApp app) : IAsyncLifetime
{
    protected TestApp App { get; } = app;

    protected static string CurrentMonth => DateTime.Now.ToString("yyyy-MM");

    public Task InitializeAsync() => App.ResetAsync();

    public Task DisposeAsync() => Task.CompletedTask;

    protected object BuildItem(string invoiceNo, decimal amount, decimal taxRate = 0m, string? invoiceDate = null)
    {
        var categoryId = App.CategoryIdsByCode["TRAFFIC"];
        return new
        {
            invoiceNo,
            invoiceDate = invoiceDate ?? DateTime.Now.ToString("yyyy-MM-dd"),
            categoryId,
            amount,
            taxRate,
            description = "集成测试明细"
        };
    }

    protected async Task<ClaimDetailDto> CreateDraftAsync(
        string token, string title, decimal amount, string invoiceNo, decimal taxRate = 0m, object[]? items = null)
    {
        var categoryId = App.CategoryIdsByCode["TRAFFIC"];
        var res = await App.PostAsync<ClaimDetailDto>("/api/claims/draft", token, new
        {
            title,
            categoryId,
            remark = "集成测试",
            items = items ?? [BuildItem(invoiceNo, amount, taxRate)]
        });
        Assert.Equal(HttpStatusCode.OK, res.Status);
        return res.Data;
    }

    protected Task<ApiResponse<ClaimDetailDto>> UpdateDraftAsync(
        string token, int claimId, int version, string title, decimal amount, string invoiceNo, decimal taxRate = 0m)
    {
        var categoryId = App.CategoryIdsByCode["TRAFFIC"];
        return App.PutAsync<ClaimDetailDto>($"/api/claims/{claimId}", token, new
        {
            title,
            categoryId,
            remark = "集成测试",
            version,
            items = new[] { BuildItem(invoiceNo, amount, taxRate) }
        });
    }

    protected Task<ApiResponse<ClaimDetailDto>> SubmitAsync(string token, int claimId) =>
        App.PostAsync<ClaimDetailDto>($"/api/claims/{claimId}/submit", token);

    protected Task<ApiResponse<ClaimDetailDto>> ReviewAsync(
        string token, int claimId, string action, string? comment, int version) =>
        App.PostAsync<ClaimDetailDto>($"/api/approvals/{claimId}", token, new { action, comment, version });

    protected async Task<UserInfoDto> MeAsync(string token)
    {
        var res = await App.GetAsync<UserInfoDto>("/api/auth/me", token);
        Assert.Equal(HttpStatusCode.OK, res.Status);
        return res.Data;
    }

    protected async Task<decimal> GetUsedAmountAsync(int departmentId, string? month = null)
    {
        var financeToken = await App.TokenAsync("finance");
        var res = await App.GetAsync<BudgetOverviewDto>($"/api/budgets?month={month ?? CurrentMonth}", financeToken);
        Assert.Equal(HttpStatusCode.OK, res.Status);
        return res.Data.Items.Single(i => i.DepartmentId == departmentId).UsedAmount;
    }

    /// <summary>通过完整小额链路：员工提交 → 部门主管同意 → 财务确认打款 → 已完成。</summary>
    protected async Task<ClaimDetailDto> CompleteSmallClaimAsync(
        string employeeToken, string title, decimal amount, string invoiceNo, decimal taxRate = 0m)
    {
        var draft = await CreateDraftAsync(employeeToken, title, amount, invoiceNo, taxRate);

        var submitted = await SubmitAsync(employeeToken, draft.Id);
        Assert.Equal(HttpStatusCode.OK, submitted.Status);

        var managerToken = await App.TokenAsync("manager");
        var approved = await ReviewAsync(managerToken, draft.Id, "Approved", "同意报销", submitted.Data.Version);
        Assert.Equal(HttpStatusCode.OK, approved.Status);
        Assert.Equal("PendingPayment", approved.Data.Status);

        var financeToken = await App.TokenAsync("finance");
        var paid = await App.PostAsync<ClaimDetailDto>(
            $"/api/finance/payments/{draft.Id}/confirm", financeToken, new { version = approved.Data.Version });
        Assert.Equal(HttpStatusCode.OK, paid.Status);
        Assert.Equal("Completed", paid.Data.Status);
        return paid.Data;
    }
}
