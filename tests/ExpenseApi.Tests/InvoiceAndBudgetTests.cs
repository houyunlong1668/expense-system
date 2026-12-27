using System.Net;
using ExpenseApi.DTOs;
using Xunit;

namespace ExpenseApi.Tests;

[Collection("api")]
public class InvoiceAndBudgetTests(TestApp app) : IntegrationTestBase(app)
{
    [Fact]
    public async Task Budget_HardLimit_BlocksSubmit_WhenExceeded()
    {
        var marketEmpToken = await App.TokenAsync("market_emp");
        var marketMe = await MeAsync(marketEmpToken);
        var adminToken = await App.TokenAsync("admin");

        // 把市场部当月预算调整为 500 元
        var setBudget = await App.PutAsync<DepartmentBudgetItemDto>(
            $"/api/budgets/{marketMe.DepartmentId}?month={CurrentMonth}", adminToken, new { budgetAmount = 500m });
        Assert.Equal(HttpStatusCode.OK, setBudget.Status);
        Assert.Equal(500m, setBudget.Data.BudgetAmount);

        // 800 元超预算 → 硬拦截，保持草稿
        var draft = await CreateDraftAsync(marketEmpToken, "预算超限测试", 800m, "BUDGET-001");
        var submit = await SubmitAsync(marketEmpToken, draft.Id);
        Assert.Equal(HttpStatusCode.BadRequest, submit.Status);
        Assert.Contains("预算", submit.Message);

        var detail = await App.GetAsync<ClaimDetailDto>($"/api/claims/{draft.Id}", marketEmpToken);
        Assert.Equal(HttpStatusCode.OK, detail.Status);
        Assert.Equal("Draft", detail.Data.Status);
    }

    [Fact]
    public async Task InvoiceCheck_OnlyFlagsOccupyingClaims_AndRejectReleasesInvoice()
    {
        var employeeToken = await App.TokenAsync("employee");
        var marketEmpToken = await App.TokenAsync("market_emp");
        var managerToken = await App.TokenAsync("manager");

        // 草稿不占用发票号
        var draft = await CreateDraftAsync(employeeToken, "发票占用测试", 800m, "DUP-001");
        var checkDraft = await App.PostAsync<List<InvoiceConflictDto>>(
            "/api/claims/invoice-check", employeeToken, new { invoiceNos = new[] { " dup-001 " } });
        Assert.Equal(HttpStatusCode.OK, checkDraft.Status);
        Assert.Empty(checkDraft.Data);

        // 提交后占用发票号，预检返回冲突（对他人也不泄露单据信息）
        var submitted = await SubmitAsync(employeeToken, draft.Id);
        Assert.Equal(HttpStatusCode.OK, submitted.Status);

        var checkSubmitted = await App.PostAsync<List<InvoiceConflictDto>>(
            "/api/claims/invoice-check", marketEmpToken, new { invoiceNos = new[] { "dup-001" } });
        Assert.Equal(HttpStatusCode.OK, checkSubmitted.Status);
        var conflict = Assert.Single(checkSubmitted.Data);
        Assert.Equal("DUP-001", conflict.InvoiceNo);
        Assert.Equal(1, conflict.ActiveClaimCount);

        // 另一单据暂存草稿允许，提交时被跨单查重拦截
        var otherDraft = await CreateDraftAsync(marketEmpToken, "重复发票拦截", 800m, "dup-001");
        var blocked = await SubmitAsync(marketEmpToken, otherDraft.Id);
        Assert.Equal(HttpStatusCode.BadRequest, blocked.Status);
        Assert.Contains("重复", blocked.Message);

        // 原单据被驳回后释放发票号，另一单据可成功提交
        var rejected = await ReviewAsync(managerToken, draft.Id, "Rejected", "退回释放发票", submitted.Data.Version);
        Assert.Equal(HttpStatusCode.OK, rejected.Status);
        Assert.Equal("Rejected", rejected.Data.Status);

        var resubmitted = await SubmitAsync(marketEmpToken, otherDraft.Id);
        Assert.Equal(HttpStatusCode.OK, resubmitted.Status);
        Assert.Equal("PendingApproval", resubmitted.Data.Status);
    }
}
