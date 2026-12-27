using System.Net;
using ExpenseApi.DTOs;
using Xunit;

namespace ExpenseApi.Tests;

[Collection("api")]
public class AuditAndStatsTests(TestApp app) : IntegrationTestBase(app)
{
    [Fact]
    public async Task AuditPassed_KeepsCompleted_AppendsRecord_AndCannotRepeat()
    {
        var employeeToken = await App.TokenAsync("employee");
        var financeToken = await App.TokenAsync("finance");

        var completed = await CompleteSmallClaimAsync(employeeToken, "稽核通过测试", 800m, "AUD-PASS-001");

        // 员工无权查看或提交稽核
        var forbiddenList = await App.GetAsync<List<AuditClaimDto>>("/api/audits/claims", employeeToken);
        Assert.Equal(HttpStatusCode.Forbidden, forbiddenList.Status);

        var list = await App.GetAsync<List<AuditClaimDto>>("/api/audits/claims", financeToken);
        Assert.Equal(HttpStatusCode.OK, list.Status);
        var item = list.Data.Single(x => x.Id == completed.Id);
        Assert.Equal("Pending", item.AuditStatus);

        var passed = await App.PostAsync<ClaimDetailDto>(
            $"/api/audits/{completed.Id}", financeToken,
            new { result = "Passed", comment = "抽查无误", version = completed.Version });

        Assert.Equal(HttpStatusCode.OK, passed.Status);
        Assert.Equal("Completed", passed.Data.Status);
        Assert.NotNull(passed.Data.CompletedAt);
        Assert.Equal(
            completed.CompletedAt!.Value.ToString("yyyy-MM-dd HH:mm:ss"),
            passed.Data.CompletedAt!.Value.ToString("yyyy-MM-dd HH:mm:ss"));

        var auditRecord = passed.Data.ApprovalRecords.Last();
        Assert.Equal("Approved", auditRecord.Action);
        Assert.Equal("Finance", auditRecord.ApproverRole);
        Assert.StartsWith("事后稽核通过", auditRecord.Comment);
        Assert.Equal(2, auditRecord.StepNo); // 本轮快照最大节点号 + 1

        var repeat = await App.PostAsync<ClaimDetailDto>(
            $"/api/audits/{completed.Id}", financeToken,
            new { result = "Passed", comment = "重复稽核", version = passed.Data.Version });
        Assert.Equal(HttpStatusCode.BadRequest, repeat.Status);
    }

    [Fact]
    public async Task AuditRejected_ReleasesBudget_KeepsInvoiceLocked_ExcludedFromStats_AndTerminal()
    {
        var employeeToken = await App.TokenAsync("employee");
        var financeToken = await App.TokenAsync("finance");
        var me = await MeAsync(employeeToken);

        var claimA = await CompleteSmallClaimAsync(employeeToken, "稽核驳回测试A", 800m, "AUD-REJ-A", 0.03m);
        var claimB = await CompleteSmallClaimAsync(employeeToken, "稽核通过测试B", 600m, "AUD-REJ-B", 0.03m);
        Assert.Equal(1400m, await GetUsedAmountAsync(me.DepartmentId));

        var statsBefore = await App.GetAsync<StatsOverviewDto>("/api/stats/overview?months=6", financeToken);
        Assert.Equal(HttpStatusCode.OK, statsBefore.Status);
        Assert.Equal(1400m, statsBefore.Data.TotalAmount);
        Assert.Equal(2, statsBefore.Data.TotalClaimCount);

        // 造假驳回必须填写意见
        var noReason = await App.PostAsync<ClaimDetailDto>(
            $"/api/audits/{claimA.Id}", financeToken,
            new { result = "Rejected", comment = "", version = claimA.Version });
        Assert.Equal(HttpStatusCode.BadRequest, noReason.Status);

        var rejected = await App.PostAsync<ClaimDetailDto>(
            $"/api/audits/{claimA.Id}", financeToken,
            new { result = "Rejected", comment = "认定造假", version = claimA.Version });
        Assert.Equal(HttpStatusCode.OK, rejected.Status);
        Assert.Equal("AuditRejected", rejected.Data.Status);
        Assert.NotNull(rejected.Data.CompletedAt); // 保留原打款归档时间
        var auditRecord = rejected.Data.ApprovalRecords.Last();
        Assert.Equal("Rejected", auditRecord.Action);
        Assert.StartsWith("事后稽核认定造假驳回：", auditRecord.Comment);

        // 预算释放，但发票号继续锁定
        Assert.Equal(600m, await GetUsedAmountAsync(me.DepartmentId));

        var reuseDraft = await CreateDraftAsync(employeeToken, "复用虚假发票", 800m, "aud-rej-a");
        var reuseSubmit = await SubmitAsync(employeeToken, reuseDraft.Id);
        Assert.Equal(HttpStatusCode.BadRequest, reuseSubmit.Status);
        Assert.Contains("重复", reuseSubmit.Message);

        // 终态限制：不可修改 / 重提 / 撤回 / 作废 / 再次稽核
        Assert.Equal(HttpStatusCode.BadRequest,
            (await UpdateDraftAsync(employeeToken, claimA.Id, rejected.Data.Version, "终态修改", 800m, "AUD-REJ-A")).Status);
        Assert.Equal(HttpStatusCode.BadRequest, (await SubmitAsync(employeeToken, claimA.Id)).Status);
        Assert.Equal(HttpStatusCode.BadRequest,
            (await App.PostAsync<ClaimDetailDto>($"/api/claims/{claimA.Id}/withdraw", employeeToken)).Status);
        Assert.Equal(HttpStatusCode.BadRequest,
            (await App.PostAsync<ClaimDetailDto>($"/api/claims/{claimA.Id}/cancel", employeeToken)).Status);
        Assert.Equal(HttpStatusCode.BadRequest,
            (await App.PostAsync<ClaimDetailDto>($"/api/audits/{claimA.Id}", financeToken,
                new { result = "Passed", comment = "再次稽核", version = rejected.Data.Version })).Status);

        // 另一笔稽核通过后，统计仅计入 Completed 的 claimB
        var passedB = await App.PostAsync<ClaimDetailDto>(
            $"/api/audits/{claimB.Id}", financeToken,
            new { result = "Passed", comment = "正常", version = claimB.Version });
        Assert.Equal(HttpStatusCode.OK, passedB.Status);

        var statsAfter = await App.GetAsync<StatsOverviewDto>("/api/stats/overview?months=6", financeToken);
        Assert.Equal(HttpStatusCode.OK, statsAfter.Status);
        Assert.Equal(600m, statsAfter.Data.TotalAmount);
        Assert.Equal(1, statsAfter.Data.TotalClaimCount);
        Assert.Equal(600m, statsAfter.Data.AverageAmount);

        var rank = Assert.Single(statsAfter.Data.DepartmentRanking);
        Assert.Equal(600m, rank.Amount);
        var share = Assert.Single(statsAfter.Data.CategoryShare);
        Assert.Equal("市内交通费", share.CategoryName);
        Assert.Equal(600m, share.Amount);
    }
}
