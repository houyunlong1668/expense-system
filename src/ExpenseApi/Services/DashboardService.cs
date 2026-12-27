using ExpenseApi.Common;
using ExpenseApi.Data;
using ExpenseApi.DTOs;
using ExpenseApi.Models;
using Microsoft.EntityFrameworkCore;

namespace ExpenseApi.Services;

public interface IDashboardService
{
    Task<DashboardOverviewDto> GetOverviewAsync(int userId);
}

/// <summary>
/// 角色化报销进度看板：按当前登录人角色裁剪数据范围，返回进度统计、下一步提示、单据进度卡片与最近通知。
/// 实时性由 /api/dashboard/stream（SSE）推送刷新信号 + 前端 30 秒兜底轮询共同保障。
/// </summary>
public class DashboardService(AppDbContext db) : IDashboardService
{
    public async Task<DashboardOverviewDto> GetOverviewAsync(int userId)
    {
        var user = await db.Users.AsNoTracking()
            .Include(u => u.Department)
            .FirstOrDefaultAsync(u => u.Id == userId)
            ?? throw new BusinessException("当前用户不存在", 401);
        if (!user.IsActive)
            throw new BusinessException("当前账号已被停用", 401);

        var role = user.Role;
        var scopeQuery = BuildScopeQuery(user);

        // 1. 数据范围内按状态聚合（单据数、金额）
        var statusGroups = await scopeQuery.AsNoTracking()
            .GroupBy(c => c.Status)
            .Select(g => new
            {
                Status = g.Key,
                Count = g.Count(),
                Amount = g.Sum(c => c.TotalAmount)
            })
            .ToListAsync();

        int CountOf(ClaimStatus s) => statusGroups.FirstOrDefault(g => g.Status == s)?.Count ?? 0;
        decimal AmountOf(ClaimStatus s) => statusGroups.FirstOrDefault(g => g.Status == s)?.Amount ?? 0m;

        var draftCount = CountOf(ClaimStatus.Draft);
        var pendingApprovalCount = CountOf(ClaimStatus.PendingApproval);
        var pendingPaymentCount = CountOf(ClaimStatus.PendingPayment);
        var completedCount = CountOf(ClaimStatus.Completed);
        var rejectedCount = CountOf(ClaimStatus.Rejected);
        var withdrawnCount = CountOf(ClaimStatus.Withdrawn);
        var cancelledCount = CountOf(ClaimStatus.Cancelled);
        var auditRejectedCount = CountOf(ClaimStatus.AuditRejected);
        var totalCount = statusGroups.Sum(g => g.Count);

        var pendingAmount = AmountOf(ClaimStatus.PendingApproval) + AmountOf(ClaimStatus.PendingPayment);
        var completedAmount = AmountOf(ClaimStatus.Completed);
        var returnedAmount = AmountOf(ClaimStatus.Rejected) + AmountOf(ClaimStatus.Withdrawn);

        // 2. 当前登录人自己可操作的草稿/驳回/撤回单据（用于提示与待办数）
        var ownEditable = await db.ExpenseClaims.AsNoTracking()
            .Where(c => c.UserId == userId
                && (c.Status == ClaimStatus.Draft
                    || c.Status == ClaimStatus.Rejected
                    || c.Status == ClaimStatus.Withdrawn))
            .OrderByDescending(c => c.UpdatedAt).ThenByDescending(c => c.Id)
            .Select(c => new { c.Id, c.Status })
            .ToListAsync();

        var ownDraftCount = ownEditable.Count(c => c.Status == ClaimStatus.Draft);
        var ownReturnedCount = ownEditable.Count(c => c.Status is ClaimStatus.Rejected or ClaimStatus.Withdrawn);
        var ownEditableCount = ownDraftCount + ownReturnedCount;
        var firstDraftId = ownEditable.FirstOrDefault(c => c.Status == ClaimStatus.Draft)?.Id;
        var firstReturnedId = ownEditable.FirstOrDefault(c => c.Status is ClaimStatus.Rejected or ClaimStatus.Withdrawn)?.Id;

        var ownAuditRejected = await db.ExpenseClaims.AsNoTracking()
            .Where(c => c.UserId == userId && c.Status == ClaimStatus.AuditRejected)
            .OrderByDescending(c => c.UpdatedAt).ThenByDescending(c => c.Id)
            .Select(c => c.Id)
            .ToListAsync();
        var ownAuditRejectedCount = ownAuditRejected.Count;
        int? firstAuditRejectedId = ownAuditRejected.Count > 0 ? ownAuditRejected[0] : null;

        // 3. 当前角色真正需要处理的业务待办（排除本人申请，主管限本部门）
        var myPendingApproval = 0;
        if (role is UserRole.DeptManager or UserRole.Finance or UserRole.Leader)
        {
            var pendingRoleQuery = db.ExpenseClaims.AsNoTracking()
                .Where(c => c.Status == ClaimStatus.PendingApproval
                    && c.CurrentApproverRole == role
                    && c.UserId != userId);
            if (role == UserRole.DeptManager)
                pendingRoleQuery = pendingRoleQuery.Where(c => c.DepartmentId == user.DepartmentId);
            myPendingApproval = await pendingRoleQuery.CountAsync();
        }
        var myPendingPayment = role == UserRole.Finance
            ? await db.ExpenseClaims.AsNoTracking().CountAsync(c => c.Status == ClaimStatus.PendingPayment)
            : 0;

        // 4. 查看当前数据范围内单据，按角色优先级挑出最需要关注的 8 张
        var rawClaims = await scopeQuery.AsNoTracking()
            .OrderByDescending(c => c.UpdatedAt).ThenByDescending(c => c.Id)
            .Select(c => new
            {
                c.Id,
                c.ClaimNo,
                c.Title,
                c.UserId,
                ApplicantName = c.Applicant.RealName,
                c.DepartmentId,
                DepartmentName = c.Department.Name,
                c.TotalAmount,
                c.Status,
                c.CurrentRound,
                c.CurrentStep,
                c.CurrentApproverRole,
                c.SubmittedAt,
                c.UpdatedAt
            })
            .ToListAsync();

        var firstApprovalActionableId = rawClaims
            .Where(c => role is UserRole.DeptManager or UserRole.Finance or UserRole.Leader
                && c.Status == ClaimStatus.PendingApproval
                && c.CurrentApproverRole == role
                && c.UserId != userId
                && (role != UserRole.DeptManager || c.DepartmentId == user.DepartmentId))
            .OrderByDescending(c => c.UpdatedAt)
            .Select(c => (int?)c.Id)
            .FirstOrDefault();
        var firstPendingPaymentId = rawClaims
            .Where(c => c.Status == ClaimStatus.PendingPayment)
            .OrderByDescending(c => c.UpdatedAt)
            .Select(c => (int?)c.Id)
            .FirstOrDefault();

        int PriorityOf(ClaimStatus status, UserRole? currentRole, int claimUserId, int departmentId)
        {
            if (role == UserRole.Admin)
            {
                return status switch
                {
                    ClaimStatus.PendingApproval => 0,
                    ClaimStatus.PendingPayment => 1,
                    ClaimStatus.Rejected or ClaimStatus.Withdrawn or ClaimStatus.AuditRejected => 2,
                    ClaimStatus.Completed => 3,
                    ClaimStatus.Cancelled => 4,
                    _ => 5
                };
            }
            if (IsActionable(status, currentRole, claimUserId, departmentId)) return 0;
            if (role == UserRole.Employee)
            {
                return status switch
                {
                    ClaimStatus.Draft => 0,
                    ClaimStatus.Rejected or ClaimStatus.Withdrawn or ClaimStatus.AuditRejected => 1,
                    ClaimStatus.PendingApproval => 2,
                    ClaimStatus.PendingPayment => 3,
                    ClaimStatus.Completed => 4,
                    _ => 5
                };
            }
            return status switch
            {
                ClaimStatus.PendingApproval => 1,
                ClaimStatus.PendingPayment => 2,
                ClaimStatus.Rejected or ClaimStatus.Withdrawn or ClaimStatus.AuditRejected => 3,
                ClaimStatus.Completed => 4,
                ClaimStatus.Cancelled => 5,
                _ => 6
            };
        }

        bool IsActionable(ClaimStatus status, UserRole? currentRole, int claimUserId, int departmentId) => role switch
        {
            UserRole.Employee => claimUserId == userId
                && status is ClaimStatus.Draft or ClaimStatus.Rejected or ClaimStatus.Withdrawn,
            UserRole.DeptManager => status == ClaimStatus.PendingApproval
                && currentRole == UserRole.DeptManager
                && departmentId == user.DepartmentId
                && claimUserId != userId,
            UserRole.Finance => (status == ClaimStatus.PendingApproval
                    && currentRole == UserRole.Finance
                    && claimUserId != userId)
                || status == ClaimStatus.PendingPayment,
            UserRole.Leader => status == ClaimStatus.PendingApproval
                && currentRole == UserRole.Leader
                && claimUserId != userId,
            _ => false
        };

        var focusClaims = rawClaims
            .OrderBy(c => PriorityOf(c.Status, c.CurrentApproverRole, c.UserId, c.DepartmentId))
            .ThenByDescending(c => c.UpdatedAt)
            .ThenByDescending(c => c.Id)
            .Take(8)
            .ToList();

        var focusIds = focusClaims.Select(c => c.Id).ToList();
        var stepRows = await db.ClaimApprovalSteps.AsNoTracking()
            .Where(s => focusIds.Contains(s.ClaimId))
            .OrderBy(s => s.StepNo)
            .Select(s => new { s.ClaimId, s.Round, s.StepNo, s.ApproverRole, s.NodeStatus, s.ActedAt })
            .ToListAsync();

        var rejectedRecords = await db.ApprovalRecords.AsNoTracking()
            .Where(r => focusIds.Contains(r.ClaimId) && r.Action == ApprovalActionType.Rejected)
            .Select(r => new { r.ClaimId, r.Round, r.StepNo, r.ApproverRole })
            .ToListAsync();

        var claimCards = new List<DashboardClaimProgressDto>(focusClaims.Count);
        foreach (var c in focusClaims)
        {
            var steps = stepRows
                .Where(s => s.ClaimId == c.Id && s.Round == c.CurrentRound)
                .OrderBy(s => s.StepNo)
                .Select(s => new DashboardStepDto(
                    s.StepNo,
                    s.ApproverRole.ToString(),
                    EnumLabels.RoleLabel(s.ApproverRole),
                    s.NodeStatus.ToString(),
                    EnumLabels.NodeStatusLabel(s.NodeStatus),
                    s.ActedAt))
                .ToList();

            var paymentRejected = rejectedRecords.Any(r =>
                r.ClaimId == c.Id && r.Round == c.CurrentRound
                && r.ApproverRole == UserRole.Finance && r.StepNo > steps.Count);

            var actionable = IsActionable(c.Status, c.CurrentApproverRole, c.UserId, c.DepartmentId);
            var actionText = role switch
            {
                UserRole.Employee when actionable => c.Status == ClaimStatus.Draft ? "去完善并提交" : "去修改重提",
                UserRole.DeptManager when actionable => "去审批",
                UserRole.Finance when actionable => c.Status == ClaimStatus.PendingPayment ? "去复核打款" : "去财务复核",
                UserRole.Leader when actionable => "去终审",
                _ => null
            };

            claimCards.Add(new DashboardClaimProgressDto(
                c.Id,
                c.ClaimNo,
                c.Title,
                c.ApplicantName,
                c.DepartmentName,
                c.TotalAmount,
                c.Status.ToString(),
                EnumLabels.StatusLabel(c.Status),
                c.CurrentRound,
                c.CurrentStep,
                steps.Count,
                c.CurrentApproverRole?.ToString(),
                c.CurrentApproverRole.HasValue ? EnumLabels.RoleLabel(c.CurrentApproverRole.Value) : null,
                BuildProgressHint(c.Status, c.CurrentStep, steps.Count, c.CurrentApproverRole, paymentRejected),
                actionable,
                actionText,
                c.SubmittedAt,
                c.UpdatedAt,
                steps));
        }

        // 5. 角色化提示：先告诉用户“我现在该做什么”，再说明原因与入口
        var prompts = new List<DashboardPromptDto>();

        void AddPrompt(string key, string title, string description, string actionText, string targetPath, string tone, int count)
        {
            prompts.Add(new DashboardPromptDto(key, title, description, actionText, targetPath, tone, count));
        }

        void AddOwnEditablePrompts()
        {
            if (role == UserRole.Admin) return;
            if (ownAuditRejectedCount > 0)
            {
                AddPrompt(
                    "own-audit-rejected",
                    $"有 {ownAuditRejectedCount} 张单据被事后稽核认定造假并驳回",
                    "该状态为终态，不可修改或重新提交；预算占用已释放、发票号继续锁定防止重复报销，请查看稽核意见并配合追回已支付款项。",
                    "查看稽核结果",
                    ownAuditRejectedCount == 1 && firstAuditRejectedId.HasValue
                        ? $"/claims/detail/{firstAuditRejectedId}"
                        : "/claims/my",
                    "danger",
                    ownAuditRejectedCount);
            }
            if (ownDraftCount > 0)
            {
                AddPrompt(
                    "own-draft",
                    $"有 {ownDraftCount} 张草稿尚未提交",
                    "草稿不占用预算与发票号。请完善发票明细并上传附件后提交审批，系统会自动校验重复发票与部门预算。",
                    "去完善并提交",
                    ownDraftCount == 1 && firstDraftId.HasValue ? $"/claims/detail/{firstDraftId}" : "/claims/my",
                    "info",
                    ownDraftCount);
            }
            if (ownReturnedCount > 0)
            {
                AddPrompt(
                    "own-returned",
                    $"有 {ownReturnedCount} 张单据待修改重提",
                    "被驳回或撤回的单据不占用预算与发票。请查看驳回/退回原因，修改明细或附件后重新提交（开启新一轮审批），也可作废。",
                    "去查看并修改",
                    ownReturnedCount == 1 && firstReturnedId.HasValue ? $"/claims/detail/{firstReturnedId}" : "/claims/my",
                    "danger",
                    ownReturnedCount);
            }
        }

        if (role == UserRole.Employee)
        {
            AddOwnEditablePrompts();
            if (pendingApprovalCount > 0)
            {
                AddPrompt(
                    "emp-approving",
                    $"有 {pendingApprovalCount} 张单据正在审批中",
                    "审批中明细与附件已冻结，请留意审批进度与站内消息，无需重复提交。",
                    "查看进度",
                    "/claims/my",
                    "warning",
                    pendingApprovalCount);
            }
            if (pendingPaymentCount > 0)
            {
                AddPrompt(
                    "emp-pending-payment",
                    $"有 {pendingPaymentCount} 张单据已通过审批，等待财务打款",
                    "无需您操作，财务确认打款后会通知您；如财务复核退回，请按原因修改后重新提交。",
                    "查看进度",
                    "/claims/my",
                    "primary",
                    pendingPaymentCount);
            }
            if (prompts.Count == 0)
            {
                AddPrompt(
                    "emp-empty",
                    "当前没有待你处理的事项",
                    "可以新建一张报销单；已完成的报销可在「我的报销」中查询历史和打款进度。",
                    "新建报销单",
                    "/claims/create",
                    "success",
                    0);
            }
        }
        else if (role == UserRole.DeptManager)
        {
            if (myPendingApproval > 0)
            {
                AddPrompt(
                    "mgr-todo",
                    $"本部门有 {myPendingApproval} 张单据等待您审批",
                    "当前处于第 1 级主管审批节点。请核对业务真实性、发票明细与附件后及时同意，或填写驳回意见（必填）。",
                    "进入审批",
                    myPendingApproval == 1 && firstApprovalActionableId.HasValue
                        ? $"/claims/detail/{firstApprovalActionableId}"
                        : "/approval/todo",
                    "warning",
                    myPendingApproval);
            }
            AddOwnEditablePrompts();
            if (prompts.Count == 0)
            {
                AddPrompt(
                    "mgr-empty",
                    "本部门当前没有待您审批的单据",
                    "可查看审批历史回顾已处理单据，或关注下方本部门报销进度；也可处理本人的报销申请。",
                    "查看审批历史",
                    "/approval/history",
                    "success",
                    0);
            }
        }
        else if (role == UserRole.Finance)
        {
            if (myPendingApproval > 0)
            {
                AddPrompt(
                    "fin-approval",
                    $"有 {myPendingApproval} 张单据等待财务复核",
                    "当前审批节点角色为财务，请核对票据、税额与附件后审批；如不合规请填写意见驳回。",
                    "去财务复核",
                    myPendingApproval == 1 && firstApprovalActionableId.HasValue
                        ? $"/claims/detail/{firstApprovalActionableId}"
                        : "/approval/todo",
                    "warning",
                    myPendingApproval);
            }
            if (myPendingPayment > 0)
            {
                AddPrompt(
                    "fin-payment",
                    $"有 {myPendingPayment} 张单据等待打款复核",
                    "这些单据审批已全部通过。请核对发票明细与附件：无误则确认打款；票据不合规则必须填写原因拒绝打款退回申请人修改。",
                    "去财务打款",
                    myPendingPayment == 1 && firstPendingPaymentId.HasValue
                        ? $"/claims/detail/{firstPendingPaymentId}"
                        : "/finance/payment",
                    "primary",
                    myPendingPayment);
            }
            AddOwnEditablePrompts();
            if (prompts.Count == 0)
            {
                AddPrompt(
                    "fin-empty",
                    "财务当前没有待复核或待打款的单据",
                    "可查看审批历史与统计报表，关注报销趋势、部门排行及费用科目占比。",
                    "查看统计报表",
                    "/stats",
                    "success",
                    0);
            }
        }
        else if (role == UserRole.Leader)
        {
            if (myPendingApproval > 0)
            {
                AddPrompt(
                    "leader-todo",
                    $"有 {myPendingApproval} 张大额单据等待终审",
                    "当前处于大额审批链终审节点。请核对金额、发票附件与预算占用后处理，或填写意见驳回。",
                    "进入终审",
                    myPendingApproval == 1 && firstApprovalActionableId.HasValue
                        ? $"/claims/detail/{firstApprovalActionableId}"
                        : "/approval/todo",
                    "danger",
                    myPendingApproval);
            }
            AddOwnEditablePrompts();
            if (prompts.Count == 0)
            {
                AddPrompt(
                    "leader-empty",
                    "当前没有待您终审的大额单据",
                    "可查看全公司报销进度与统计报表，或进入审批历史查看已处理记录。",
                    "查看审批历史",
                    "/approval/history",
                    "success",
                    0);
            }
        }
        else
        {
            AddPrompt(
                "admin-overview",
                pendingApprovalCount > 0
                    ? $"全公司当前有 {pendingApprovalCount} 张单据在审批中"
                    : "全公司当前没有在途审批单据",
                "管理员不参与业务审批。可在统计报表查看报销趋势与部门排行，在管理后台维护用户、费用科目、审批规则与部门预算。",
                "查看统计报表",
                "/stats",
                "info",
                pendingApprovalCount);
        }

        // 6. 未读与最近通知（支撑看板内的“最近动态”，并随 SSE 实时刷新）
        var noticeQuery = db.Notifications.AsNoTracking().Where(n => n.UserId == userId);
        var unreadCount = await noticeQuery.CountAsync(n => !n.IsRead);
        var notices = await noticeQuery
            .OrderByDescending(n => n.CreatedAt).ThenByDescending(n => n.Id)
            .Take(5)
            .Select(n => new DashboardNoticeDto(n.Id, n.Title, n.Content, n.RelatedClaimId, n.IsRead, n.CreatedAt))
            .ToListAsync();

        // 7. 顶部摘要卡片与角色说明
        var editableCount = ownEditableCount;
        var todoCount = role switch
        {
            UserRole.Employee => editableCount,
            UserRole.DeptManager => myPendingApproval,
            UserRole.Finance => myPendingApproval + myPendingPayment,
            UserRole.Leader => myPendingApproval,
            _ => 0
        };
        var todoLabel = role switch
        {
            UserRole.Employee => "待我处理",
            UserRole.DeptManager => "待我审批",
            UserRole.Finance => "待我处理",
            UserRole.Leader => "待我审批",
            _ => "后台管理"
        };
        var todoHint = role switch
        {
            UserRole.Employee => "草稿待提交 + 驳回/撤回待修改重提",
            UserRole.DeptManager => "本部门当前节点为部门主管且非本人申请",
            UserRole.Finance => "财务审批复核 + 待打款确认/拒绝退回",
            UserRole.Leader => "审批链终审节点等待处理",
            _ => "不参与业务审批，负责后台配置与全局查看"
        };
        var scopeLabel = role switch
        {
            UserRole.Employee => "我的报销全流程进度",
            UserRole.DeptManager => $"{user.Department.Name} · 部门审批与报销进度",
            UserRole.Finance => "全公司 · 财务复核与打款进度",
            UserRole.Leader => "全公司 · 大额终审与报销进度",
            _ => "全公司 · 报销运行总览"
        };
        var hour = DateTime.Now.Hour;
        var timeWord = hour < 12 ? "上午好" : hour < 18 ? "下午好" : "晚上好";
        var greeting = $"{user.RealName}，{timeWord}";

        return new DashboardOverviewDto(
            role.ToString(),
            EnumLabels.RoleLabel(role),
            scopeLabel,
            greeting,
            todoCount,
            todoLabel,
            todoHint,
            new DashboardCountsDto(
                totalCount,
                draftCount,
                pendingApprovalCount,
                pendingPaymentCount,
                completedCount,
                rejectedCount,
                withdrawnCount,
                cancelledCount,
                auditRejectedCount,
                myPendingApproval,
                myPendingPayment,
                editableCount),
            pendingAmount,
            completedAmount,
            returnedAmount,
            prompts,
            claimCards,
            notices,
            unreadCount,
            DateTime.Now);
    }

    private IQueryable<ExpenseClaim> BuildScopeQuery(User user)
    {
        var query = db.ExpenseClaims.AsNoTracking();
        return user.Role switch
        {
            UserRole.Employee => query.Where(c => c.UserId == user.Id),
            UserRole.DeptManager => query.Where(c => c.DepartmentId == user.DepartmentId && c.Status != ClaimStatus.Draft),
            _ => query.Where(c => c.Status != ClaimStatus.Draft)
        };
    }

    private static string BuildProgressHint(
        ClaimStatus status, int currentStep, int totalSteps, UserRole? currentRole, bool paymentRejected)
    {
        return status switch
        {
            ClaimStatus.Draft => "草稿尚未提交，请完善明细与附件后提交审批",
            ClaimStatus.PendingApproval => totalSteps > 0
                ? $"审批进行中：第 {currentStep}/{totalSteps} 级，等待{EnumLabels.RoleLabel(currentRole ?? UserRole.DeptManager)}审批"
                : "审批进行中，等待审批人处理",
            ClaimStatus.PendingPayment => "审批已全部通过，等待财务确认打款",
            ClaimStatus.Completed => "财务已确认打款，单据已完成归档",
            ClaimStatus.Rejected when paymentRejected => "财务打款复核已拒绝并退回，请修改后重新提交",
            ClaimStatus.Rejected => $"第 {Math.Max(1, currentStep)} 级审批未通过，请修改后重新提交",
            ClaimStatus.Withdrawn => "申请人已撤回，可修改后重新提交或作废",
            ClaimStatus.Cancelled => "单据已作废，不可再修改或提交",
            ClaimStatus.AuditRejected => "事后稽核认定造假并驳回：已撤销完成、预算释放、发票占用保留，终态不可重提",
            _ => EnumLabels.StatusLabel(status)
        };
    }
}
