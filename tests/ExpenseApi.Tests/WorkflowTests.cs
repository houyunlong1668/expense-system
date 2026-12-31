using System.Net;
using ExpenseApi.DTOs;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace ExpenseApi.Tests;

[Collection("api")]
public class WorkflowTests(TestApp app) : IntegrationTestBase(app)
{
    [Fact]
    public async Task SmallClaim_EndToEnd_OneLevelApproval_AndPayment()
    {
        var employeeToken = await App.TokenAsync("employee");
        var managerToken = await App.TokenAsync("manager");
        var financeToken = await App.TokenAsync("finance");
        var me = await MeAsync(employeeToken);

        var draft = await CreateDraftAsync(employeeToken, "小额一级审批流程", 800m, "FLOW-001", 0.03m);
        var submitted = await SubmitAsync(employeeToken, draft.Id);

        Assert.Equal(HttpStatusCode.OK, submitted.Status);
        var s = submitted.Data;
        Assert.Equal("PendingApproval", s.Status);
        Assert.Equal("DeptManager", s.CurrentApproverRole);
        Assert.Equal(1, s.CurrentStep);
        Assert.Equal(1, s.CurrentRound);
        Assert.Equal(CurrentMonth, s.BudgetMonth);
        var step = Assert.Single(s.ApprovalSteps);
        Assert.Equal("Pending", step.NodeStatus);

        // 提交后占用预算
        Assert.Equal(800m, await GetUsedAmountAsync(me.DepartmentId));

        // 主管同意（小额仅 1 级）→ 直接待打款
        var approved = await ReviewAsync(managerToken, draft.Id, "Approved", "同意报销", s.Version);
        Assert.Equal(HttpStatusCode.OK, approved.Status);
        Assert.Equal("PendingPayment", approved.Data.Status);
        Assert.Null(approved.Data.CurrentApproverRole);
        Assert.Equal("Approved", approved.Data.ApprovalSteps[0].NodeStatus);
        Assert.Single(approved.Data.ApprovalRecords);

        // 进入待打款后申请人不可撤回
        var withdraw = await App.PostAsync<ClaimDetailDto>($"/api/claims/{draft.Id}/withdraw", employeeToken);
        Assert.Equal(HttpStatusCode.BadRequest, withdraw.Status);

        // 财务确认打款 → 已完成，预算继续占用
        var paid = await App.PostAsync<ClaimDetailDto>(
            $"/api/finance/payments/{draft.Id}/confirm", financeToken, new { version = approved.Data.Version });
        Assert.Equal(HttpStatusCode.OK, paid.Status);
        Assert.Equal("Completed", paid.Data.Status);
        Assert.NotNull(paid.Data.CompletedAt);
        Assert.Equal(800m, await GetUsedAmountAsync(me.DepartmentId));
    }

    [Fact]
    public async Task LargeClaim_ThreeLevelChain_EnforcesCurrentNodeRole()
    {
        var employeeToken = await App.TokenAsync("employee");
        var managerToken = await App.TokenAsync("manager");
        var financeToken = await App.TokenAsync("finance");
        var leaderToken = await App.TokenAsync("leader");

        var draft = await CreateDraftAsync(employeeToken, "大额三级审批流程", 15000m, "LARGE-001");
        var submitted = await SubmitAsync(employeeToken, draft.Id);

        Assert.Equal(HttpStatusCode.OK, submitted.Status);
        Assert.Equal(3, submitted.Data.ApprovalSteps.Count);
        Assert.Equal(
            ["DeptManager", "Finance", "Leader"],
            submitted.Data.ApprovalSteps.Select(x => x.ApproverRole).ToArray());

        // 非当前节点角色越级审批 → 403
        var financeEarly = await ReviewAsync(financeToken, draft.Id, "Approved", "越级审批", submitted.Data.Version);
        Assert.Equal(HttpStatusCode.Forbidden, financeEarly.Status);

        var step1 = await ReviewAsync(managerToken, draft.Id, "Approved", "主管同意", submitted.Data.Version);
        Assert.Equal(HttpStatusCode.OK, step1.Status);
        Assert.Equal(2, step1.Data.CurrentStep);
        Assert.Equal("Finance", step1.Data.CurrentApproverRole);

        var leaderEarly = await ReviewAsync(leaderToken, draft.Id, "Approved", "越级审批", step1.Data.Version);
        Assert.Equal(HttpStatusCode.Forbidden, leaderEarly.Status);

        var step2 = await ReviewAsync(financeToken, draft.Id, "Approved", "财务复核", step1.Data.Version);
        Assert.Equal(HttpStatusCode.OK, step2.Status);
        Assert.Equal(3, step2.Data.CurrentStep);
        Assert.Equal("Leader", step2.Data.CurrentApproverRole);

        var step3 = await ReviewAsync(leaderToken, draft.Id, "Approved", "领导终审", step2.Data.Version);
        Assert.Equal(HttpStatusCode.OK, step3.Status);
        Assert.Equal("PendingPayment", step3.Data.Status);
        Assert.Equal(3, step3.Data.ApprovalRecords.Count);
        Assert.Equal(
            ["DeptManager", "Finance", "Leader"],
            step3.Data.ApprovalRecords.Select(r => r.ApproverRole).ToArray());
        Assert.All(step3.Data.ApprovalSteps, x => Assert.Equal("Approved", x.NodeStatus));
    }

    [Fact]
    public async Task ManagerSelfReview_IsBlocked_ButSecondManagerCanApprove()
    {
        var managerToken = await App.TokenAsync("manager");
        var manager2Token = await App.TokenAsync("manager2");

        var draft = await CreateDraftAsync(managerToken, "主管本人报销", 500m, "SELF-001");
        var submitted = await SubmitAsync(managerToken, draft.Id);
        Assert.Equal(HttpStatusCode.OK, submitted.Status);
        Assert.Equal("DeptManager", submitted.Data.CurrentApproverRole);

        // 待办列表排除本人申请的单据
        var todo = await App.GetAsync<List<ClaimSummaryDto>>("/api/approvals/todo", managerToken);
        Assert.Equal(HttpStatusCode.OK, todo.Status);
        Assert.DoesNotContain(todo.Data, c => c.Id == draft.Id);

        // 自审被拒绝
        var self = await ReviewAsync(managerToken, draft.Id, "Approved", "自审", submitted.Data.Version);
        Assert.Equal(HttpStatusCode.Forbidden, self.Status);
        Assert.Contains("自审", self.Message);

        // 同部门另一主管可以审批
        var other = await ReviewAsync(manager2Token, draft.Id, "Approved", "副主管审批", submitted.Data.Version);
        Assert.Equal(HttpStatusCode.OK, other.Status);
        Assert.Equal("PendingPayment", other.Data.Status);
    }

    [Fact]
    public async Task Reject_ReleaseOccupation_ResubmitCreatesNewRound_WithdrawAndCancelTerminal()
    {
        var employeeToken = await App.TokenAsync("employee");
        var managerToken = await App.TokenAsync("manager");
        var financeToken = await App.TokenAsync("finance");
        var me = await MeAsync(employeeToken);

        var draft = await CreateDraftAsync(employeeToken, "驳回重提与作废流程", 1200m, "REJ-001");
        var submitted = await SubmitAsync(employeeToken, draft.Id);
        Assert.Equal(HttpStatusCode.OK, submitted.Status);
        Assert.Equal(2, submitted.Data.ApprovalSteps.Count);
        Assert.Equal(1200m, await GetUsedAmountAsync(me.DepartmentId));

        var step1 = await ReviewAsync(managerToken, draft.Id, "Approved", "主管同意", submitted.Data.Version);
        Assert.Equal(HttpStatusCode.OK, step1.Status);
        Assert.Equal("Finance", step1.Data.CurrentApproverRole);

        // 驳回必须填写意见
        var emptyComment = await ReviewAsync(financeToken, draft.Id, "Rejected", "   ", step1.Data.Version);
        Assert.Equal(HttpStatusCode.BadRequest, emptyComment.Status);

        var rejected = await ReviewAsync(financeToken, draft.Id, "Rejected", "发票信息不清晰", step1.Data.Version);
        Assert.Equal(HttpStatusCode.OK, rejected.Status);
        Assert.Equal("Rejected", rejected.Data.Status);
        Assert.Null(rejected.Data.CurrentApproverRole);
        Assert.Equal("Approved", rejected.Data.ApprovalSteps[0].NodeStatus);
        Assert.Equal("Rejected", rejected.Data.ApprovalSteps[1].NodeStatus);
        Assert.Equal(2, rejected.Data.ApprovalRecords.Count);
        Assert.Equal(0m, await GetUsedAmountAsync(me.DepartmentId)); // 驳回释放预算与发票

        // 已驳回可修改，但保持原状态；随后按 Round+1 重提
        var edited = await UpdateDraftAsync(employeeToken, draft.Id, rejected.Data.Version, "修改后重新提交", 1200m, "REJ-001");
        Assert.Equal(HttpStatusCode.OK, edited.Status);
        Assert.Equal("Rejected", edited.Data.Status);

        var resubmitted = await SubmitAsync(employeeToken, draft.Id);
        Assert.Equal(HttpStatusCode.OK, resubmitted.Status);
        Assert.Equal("PendingApproval", resubmitted.Data.Status);
        Assert.Equal(2, resubmitted.Data.CurrentRound);
        Assert.Equal(2, resubmitted.Data.ApprovalSteps.Count);
        Assert.All(resubmitted.Data.ApprovalSteps, x => Assert.Equal("Pending", x.NodeStatus));

        // 旧轮次快照永久保留（2 轮 × 2 级 = 4 条）
        var totalSnapshots = await App.WithDbAsync(db => db.ClaimApprovalSteps.CountAsync(x => x.ClaimId == draft.Id));
        Assert.Equal(4, totalSnapshots);

        // 撤回：本轮未审节点置 Skipped，释放预算
        var withdrawn = await App.PostAsync<ClaimDetailDto>($"/api/claims/{draft.Id}/withdraw", employeeToken);
        Assert.Equal(HttpStatusCode.OK, withdrawn.Status);
        Assert.Equal("Withdrawn", withdrawn.Data.Status);
        Assert.All(withdrawn.Data.ApprovalSteps, x => Assert.Equal("Skipped", x.NodeStatus));
        Assert.Equal(0m, await GetUsedAmountAsync(me.DepartmentId));

        // 已撤回不可物理删除，只能作废
        Assert.Equal(HttpStatusCode.BadRequest, (await App.DeleteAsync<object>($"/api/claims/{draft.Id}", employeeToken)).Status);

        var cancelled = await App.PostAsync<ClaimDetailDto>($"/api/claims/{draft.Id}/cancel", employeeToken);
        Assert.Equal(HttpStatusCode.OK, cancelled.Status);
        Assert.Equal("Cancelled", cancelled.Data.Status);

        // 作废为终态：不可修改 / 重提 / 再作废 / 删除
        Assert.Equal(HttpStatusCode.BadRequest,
            (await UpdateDraftAsync(employeeToken, draft.Id, cancelled.Data.Version, "作废后修改", 10m, "REJ-001")).Status);
        Assert.Equal(HttpStatusCode.BadRequest, (await SubmitAsync(employeeToken, draft.Id)).Status);
        Assert.Equal(HttpStatusCode.BadRequest,
            (await App.PostAsync<ClaimDetailDto>($"/api/claims/{draft.Id}/cancel", employeeToken)).Status);
        Assert.Equal(HttpStatusCode.BadRequest,
            (await App.DeleteAsync<object>($"/api/claims/{draft.Id}", employeeToken)).Status);
    }

    [Fact]
    public async Task FinanceRejectPayment_ReturnsToRejected_RecordsReason_AndAllowsResubmit()
    {
        var employeeToken = await App.TokenAsync("employee");
        var managerToken = await App.TokenAsync("manager");
        var financeToken = await App.TokenAsync("finance");
        var me = await MeAsync(employeeToken);

        var draft = await CreateDraftAsync(employeeToken, "财务拒绝打款流程", 800m, "FINREJ-001");
        var submitted = await SubmitAsync(employeeToken, draft.Id);
        var approved = await ReviewAsync(managerToken, draft.Id, "Approved", "同意", submitted.Data.Version);
        Assert.Equal("PendingPayment", approved.Data.Status);

        var emptyReason = await App.PostAsync<ClaimDetailDto>(
            $"/api/finance/payments/{draft.Id}/reject", financeToken, new { comment = "", version = approved.Data.Version });
        Assert.Equal(HttpStatusCode.BadRequest, emptyReason.Status);

        var rejected = await App.PostAsync<ClaimDetailDto>(
            $"/api/finance/payments/{draft.Id}/reject", financeToken, new { comment = "金额与发票不符", version = approved.Data.Version });
        Assert.Equal(HttpStatusCode.OK, rejected.Status);
        Assert.Equal("Rejected", rejected.Data.Status);

        var record = rejected.Data.ApprovalRecords.Last();
        Assert.Equal("Finance", record.ApproverRole);
        Assert.Equal("Rejected", record.Action);
        Assert.Equal(2, record.StepNo); // 本轮最大节点号 + 1
        Assert.StartsWith("财务打款复核退回：", record.Comment);
        Assert.Contains("金额与发票不符", record.Comment);
        Assert.Equal(0m, await GetUsedAmountAsync(me.DepartmentId));

        var resubmitted = await SubmitAsync(employeeToken, draft.Id);
        Assert.Equal(HttpStatusCode.OK, resubmitted.Status);
        Assert.Equal("PendingApproval", resubmitted.Data.Status);
        Assert.Equal(2, resubmitted.Data.CurrentRound);
    }

    [Fact]
    public async Task ConcurrentApproval_OnlyOneSucceeds_AndOnlyOneRecordIsWritten()
    {
        var employeeToken = await App.TokenAsync("employee");
        var managerToken = await App.TokenAsync("manager");

        var draft = await CreateDraftAsync(employeeToken, "并发审批测试", 800m, "CONC-001");
        var submitted = await SubmitAsync(employeeToken, draft.Id);
        var version = submitted.Data.Version;

        var results = await Task.WhenAll(
            ReviewAsync(managerToken, draft.Id, "Approved", "并发同意 A", version),
            ReviewAsync(managerToken, draft.Id, "Approved", "并发同意 B", version));

        Assert.Equal(1, results.Count(r => r.Status == HttpStatusCode.OK));
        Assert.All(results.Where(r => r.Status != HttpStatusCode.OK),
            r => Assert.True(r.Status is HttpStatusCode.BadRequest or HttpStatusCode.Conflict,
                $"并发失败方应返回 400/409，实际 HTTP {(int)r.Status}"));

        var recordCount = await App.WithDbAsync(db => db.ApprovalRecords.CountAsync(r => r.ClaimId == draft.Id));
        Assert.Equal(1, recordCount);
    }

    [Fact]
    public async Task SubmitPrecheck_Blocks_WhenSoleDepartmentManagerSubmitsOwnClaim()
    {
        var adminToken = await App.TokenAsync("admin");
        var users = await App.GetAsync<List<AdminUserDto>>("/api/admin/users", adminToken);
        var manager2 = users.Data.Single(u => u.Username == "manager2");

        var disabled = await App.PutAsync<AdminUserDto>($"/api/admin/users/{manager2.Id}", adminToken, new
        {
            realName = manager2.RealName,
            role = "DeptManager",
            departmentId = manager2.DepartmentId,
            isActive = false
        });
        Assert.Equal(HttpStatusCode.OK, disabled.Status);

        var managerToken = await App.TokenAsync("manager");
        var draft = await CreateDraftAsync(managerToken, "唯一主管提交预检", 500m, "PRECHK-001");

        var submit = await SubmitAsync(managerToken, draft.Id);
        Assert.Equal(HttpStatusCode.BadRequest, submit.Status);
        Assert.Contains("没有可审批的启用人员", submit.Message);

        var detail = await App.GetAsync<ClaimDetailDto>($"/api/claims/{draft.Id}", managerToken);
        Assert.Equal(HttpStatusCode.OK, detail.Status);
        Assert.Equal("Draft", detail.Data.Status);
    }

    [Fact]
    public async Task DepartmentTransfer_ExistingDraft_SubmitsUnderNewDepartment()
    {
        var adminToken = await App.TokenAsync("admin");
        var oldEmployeeToken = await App.TokenAsync("employee");
        var oldManagerToken = await App.TokenAsync("manager"); // 研发部主管
        var newManagerToken = await App.TokenAsync("market_mgr"); // 市场部主管

        var users = await App.GetAsync<List<AdminUserDto>>("/api/admin/users", adminToken);
        Assert.Equal(HttpStatusCode.OK, users.Status);
        var employee = users.Data.Single(u => u.Username == "employee");
        var marketEmp = users.Data.Single(u => u.Username == "market_emp");
        var oldDeptId = employee.DepartmentId;
        var newDeptId = marketEmp.DepartmentId;
        Assert.NotEqual(oldDeptId, newDeptId);

        // 调岗前在旧部门创建草稿
        var draft = await CreateDraftAsync(oldEmployeeToken, "调岗前创建的草稿", 500m, "TRANSFER-001");

        // 管理员把员工调到市场部；旧 Token 因部门变更立即 401
        var moved = await App.PutAsync<AdminUserDto>($"/api/admin/users/{employee.Id}", adminToken, new
        {
            realName = employee.RealName,
            role = "Employee",
            departmentId = newDeptId,
            isActive = true
        });
        Assert.Equal(HttpStatusCode.OK, moved.Status);
        Assert.Equal(HttpStatusCode.Unauthorized, (await App.GetAsync<UserInfoDto>("/api/auth/me", oldEmployeeToken)).Status);

        // 重新登录后提交旧草稿：应按新部门校验预算、占用预算并交给新部门主管审批
        var relogin = await App.PostAsync<LoginResponse>("/api/auth/login", null,
            new { username = "employee", password = "123456" });
        Assert.Equal(HttpStatusCode.OK, relogin.Status);
        var newEmployeeToken = relogin.Data.Token;

        var submitted = await SubmitAsync(newEmployeeToken, draft.Id);
        Assert.Equal(HttpStatusCode.OK, submitted.Status);
        Assert.Equal(newDeptId, submitted.Data.DepartmentId);
        Assert.Equal("PendingApproval", submitted.Data.Status);
        Assert.Equal("DeptManager", submitted.Data.CurrentApproverRole);

        // 预算占用记在新部门，旧部门不占用
        Assert.Equal(500m, await GetUsedAmountAsync(newDeptId));
        Assert.Equal(0m, await GetUsedAmountAsync(oldDeptId));

        // 新部门主管待办可见且可审批；旧部门主管不能审批
        var newTodo = await App.GetAsync<List<ClaimSummaryDto>>("/api/approvals/todo", newManagerToken);
        Assert.Contains(newTodo.Data, c => c.Id == draft.Id);

        var oldReview = await ReviewAsync(oldManagerToken, draft.Id, "Approved", "旧部门主管审批", submitted.Data.Version);
        Assert.Equal(HttpStatusCode.Forbidden, oldReview.Status);

        var approved = await ReviewAsync(newManagerToken, draft.Id, "Approved", "新部门主管审批", submitted.Data.Version);
        Assert.Equal(HttpStatusCode.OK, approved.Status);
        Assert.Equal("PendingPayment", approved.Data.Status);
    }
}
