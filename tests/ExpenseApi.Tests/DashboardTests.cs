using System.Net;
using ExpenseApi.DTOs;
using Xunit;

namespace ExpenseApi.Tests;

[Collection("api")]
public class DashboardTests(TestApp app) : IntegrationTestBase(app)
{
    [Fact]
    public async Task DashboardOverview_ScopesClaimsByRole_AndNeverLeaksOtherDepartments()
    {
        var employeeToken = await App.TokenAsync("employee");
        var marketEmpToken = await App.TokenAsync("market_emp");
        var marketMgrToken = await App.TokenAsync("market_mgr");
        var managerToken = await App.TokenAsync("manager");
        var financeToken = await App.TokenAsync("finance");

        var empDraft = await CreateDraftAsync(employeeToken, "看板员工草稿", 100m, "DASH-DRAFT");
        var empSubmitted = await CreateDraftAsync(employeeToken, "看板员工已提交", 800m, "DASH-EMP");
        Assert.Equal(HttpStatusCode.OK, (await SubmitAsync(employeeToken, empSubmitted.Id)).Status);

        var marketSubmitted = await CreateDraftAsync(marketEmpToken, "看板市场已提交", 800m, "DASH-MKT");
        Assert.Equal(HttpStatusCode.OK, (await SubmitAsync(marketEmpToken, marketSubmitted.Id)).Status);

        // 员工：仅本人全部状态单据（含草稿），不含市场部单据
        var employeeView = await App.GetAsync<DashboardOverviewDto>("/api/dashboard/overview", employeeToken);
        Assert.Equal(HttpStatusCode.OK, employeeView.Status);
        var empIds = employeeView.Data.Claims.Select(c => c.Id).ToList();
        Assert.Contains(empDraft.Id, empIds);
        Assert.Contains(empSubmitted.Id, empIds);
        Assert.DoesNotContain(marketSubmitted.Id, empIds);
        Assert.Equal(2, employeeView.Data.Counts.Total);

        // 部门主管：本部门已提交单据（排除草稿），不含市场部
        var managerView = await App.GetAsync<DashboardOverviewDto>("/api/dashboard/overview", managerToken);
        Assert.Equal(HttpStatusCode.OK, managerView.Status);
        var mgrIds = managerView.Data.Claims.Select(c => c.Id).ToList();
        Assert.Contains(empSubmitted.Id, mgrIds);
        Assert.DoesNotContain(empDraft.Id, mgrIds);
        Assert.DoesNotContain(marketSubmitted.Id, mgrIds);
        Assert.Equal(1, managerView.Data.Counts.Total);
        Assert.Equal(1, managerView.Data.TodoCount);

        // 市场部主管：只看到市场部已提交单据
        var marketMgrView = await App.GetAsync<DashboardOverviewDto>("/api/dashboard/overview", marketMgrToken);
        Assert.Equal(HttpStatusCode.OK, marketMgrView.Status);
        var marketIds = marketMgrView.Data.Claims.Select(c => c.Id).ToList();
        Assert.Contains(marketSubmitted.Id, marketIds);
        Assert.DoesNotContain(empSubmitted.Id, marketIds);
        Assert.DoesNotContain(empDraft.Id, marketIds);

        // 财务：全公司已提交单据（排除草稿）
        var financeView = await App.GetAsync<DashboardOverviewDto>("/api/dashboard/overview", financeToken);
        Assert.Equal(HttpStatusCode.OK, financeView.Status);
        var financeIds = financeView.Data.Claims.Select(c => c.Id).ToList();
        Assert.Contains(empSubmitted.Id, financeIds);
        Assert.Contains(marketSubmitted.Id, financeIds);
        Assert.DoesNotContain(empDraft.Id, financeIds);
        Assert.Equal(2, financeView.Data.Counts.Total);
    }
}
