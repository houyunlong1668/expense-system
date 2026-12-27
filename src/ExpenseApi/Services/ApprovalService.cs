using ExpenseApi.Common;
using ExpenseApi.Data;
using ExpenseApi.DTOs;
using ExpenseApi.Models;
using Microsoft.EntityFrameworkCore;

namespace ExpenseApi.Services;

public interface IApprovalService
{
    Task<List<ClaimSummaryDto>> GetTodoAsync(int userId);
    Task<List<ApprovalHistoryItemDto>> GetHistoryAsync(int userId);
    Task<ClaimDetailDto> ReviewAsync(int userId, int claimId, ReviewClaimRequest request);
}

public class ApprovalService(AppDbContext db, IClaimService claimService) : IApprovalService
{
    public async Task<List<ClaimSummaryDto>> GetTodoAsync(int userId)
    {
        var user = await GetActiveUserAsync(userId);

        if (!ClaimStatusSets.ApproverRoles.Contains(user.Role))
            return new List<ClaimSummaryDto>();

        var query = db.ExpenseClaims
            .AsNoTracking()
            .Where(c => c.Status == ClaimStatus.PendingApproval
                && c.CurrentApproverRole == user.Role
                && c.UserId != userId
                && c.ApprovalSteps.Any(s => s.Round == c.CurrentRound && s.StepNo == c.CurrentStep && s.NodeStatus == ApprovalNodeStatus.Pending));

        if (user.Role == UserRole.DeptManager)
            query = query.Where(c => c.DepartmentId == user.DepartmentId);

        return await ClaimSummaryMapping.ToSummaryListAsync(query, orderBySubmittedAt: true);
    }

    public async Task<List<ApprovalHistoryItemDto>> GetHistoryAsync(int userId)
    {
        _ = await GetActiveUserAsync(userId);

        var rows = await db.ApprovalRecords
            .AsNoTracking()
            .Where(r => r.ApproverId == userId)
            .OrderByDescending(r => r.CreatedAt)
            .ThenByDescending(r => r.Id)
            .Select(r => new
            {
                r.Id, r.ClaimId,
                ClaimNo = r.Claim.ClaimNo,
                Title = r.Claim.Title,
                ApplicantName = r.Claim.Applicant.RealName,
                DepartmentName = r.Claim.Department.Name,
                TotalAmount = r.Claim.TotalAmount,
                ClaimStatus = r.Claim.Status,
                r.Round, r.StepNo, r.ApproverRole, r.Action, r.Comment, r.CreatedAt
            })
            .ToListAsync();

        return rows.Select(r => new ApprovalHistoryItemDto(
            r.Id, r.ClaimId, r.ClaimNo, r.Title, r.ApplicantName, r.DepartmentName,
            r.TotalAmount, r.ClaimStatus.ToString(), EnumLabels.StatusLabel(r.ClaimStatus),
            r.Round, r.StepNo,
            r.ApproverRole.ToString(), EnumLabels.RoleLabel(r.ApproverRole),
            r.Action.ToString(), EnumLabels.ActionLabel(r.Action),
            r.Comment, r.CreatedAt)).ToList();
    }

    public async Task<ClaimDetailDto> ReviewAsync(int userId, int claimId, ReviewClaimRequest request)
    {
        var user = await GetActiveUserAsync(userId);
        if (!ClaimStatusSets.ApproverRoles.Contains(user.Role))
            throw new BusinessException("当前账号角色不具备业务审批权限", 403);
        if (!Enum.IsDefined(typeof(ApprovalActionType), request.Action))
            throw new BusinessException("审批动作不合法，仅支持通过或驳回");

        if (request.Action == ApprovalActionType.Rejected && string.IsNullOrWhiteSpace(request.Comment))
            throw new BusinessException("驳回时必须填写审批意见（说明驳回原因）");

        var now = DateTime.Now;
        var comment = request.Comment?.Trim() ?? string.Empty;

        await using var tx = await db.Database.BeginTransactionAsync();
        try
        {
            // 统一加锁顺序：先锁定单据主表行，再读写审批节点/审批记录/通知，避免并发审批与撤回互相死锁
            var claim = await db.ExpenseClaims
                .FromSqlInterpolated($"SELECT * FROM ExpenseClaims WHERE Id = {claimId} FOR UPDATE")
                .FirstOrDefaultAsync()
                ?? throw new BusinessException("报销单不存在", 404);

            if (claim.Status != ClaimStatus.PendingApproval)
                throw new BusinessException($"单据当前状态为「{EnumLabels.StatusLabel(claim.Status)}」，不在审批中，可能已被他人处理");
            if (claim.Version != request.Version)
                throw new BusinessException("该单据刚被其他人处理，请刷新后查看最新进度", 409);
            if (user.Role != claim.CurrentApproverRole)
            {
                var expectedLabel = claim.CurrentApproverRole.HasValue ? EnumLabels.RoleLabel(claim.CurrentApproverRole.Value) : "未知";
                throw new BusinessException($"当前节点应由【{expectedLabel}】角色审批，您的角色（{EnumLabels.RoleLabel(user.Role)}）无权操作此节点", 403);
            }
            if (user.Role == UserRole.DeptManager && user.DepartmentId != claim.DepartmentId)
                throw new BusinessException("部门主管只能审批本部门提交的报销单", 403);
            if (claim.UserId == userId)
                throw new BusinessException("不能审批本人提交的报销单（自审回避）", 403);

            // 加载本轮全部节点快照，核对当前节点状态
            var steps = await db.ClaimApprovalSteps
                .Where(s => s.ClaimId == claimId && s.Round == claim.CurrentRound)
                .OrderBy(s => s.StepNo)
                .ToListAsync();

            var currentStepEntity = steps.FirstOrDefault(s => s.StepNo == claim.CurrentStep)
                ?? throw new BusinessException("单据审批链快照缺失当前节点，请联系管理员处理", 500);
            if (currentStepEntity.NodeStatus != ApprovalNodeStatus.Pending)
                throw new BusinessException("当前审批节点已被处理，请勿重复审批", 409);

            // 写不可篡改审批审计流水（数据库 (ClaimId, Round, StepNo) 唯一索引兜底）
            db.ApprovalRecords.Add(new ApprovalRecord
            {
                ClaimId = claimId,
                Round = claim.CurrentRound,
                StepNo = currentStepEntity.StepNo,
                ApproverId = userId,
                ApproverRole = user.Role,
                Action = request.Action,
                Comment = comment,
                CreatedAt = now
            });

            if (request.Action == ApprovalActionType.Rejected)
            {
                currentStepEntity.NodeStatus = ApprovalNodeStatus.Rejected;
                currentStepEntity.ActedBy = userId;
                currentStepEntity.ActedAt = now;

                // 本轮后续未审节点统一标记为“未审结”
                foreach (var s in steps.Where(s => s.StepNo > currentStepEntity.StepNo && s.NodeStatus == ApprovalNodeStatus.Pending))
                    s.NodeStatus = ApprovalNodeStatus.Skipped;

                claim.Status = ClaimStatus.Rejected;
                claim.CurrentApproverRole = null; // CurrentStep 保留在被驳回节点号便于追溯
                claim.UpdatedAt = now;
                claim.Version++;

                WorkflowNotify.AddNotifications(
                    db,
                    new[] { claim.UserId },
                    "报销单被驳回",
                    $"您的报销单「{claim.Title}」（单号 {claim.ClaimNo}）在第 {currentStepEntity.StepNo} 级（{EnumLabels.RoleLabel(user.Role)}）被驳回。审批意见：{comment}。您可修改后重新提交或作废。",
                    claimId,
                    now);
            }
            else
            {
                currentStepEntity.NodeStatus = ApprovalNodeStatus.Approved;
                currentStepEntity.ActedBy = userId;
                currentStepEntity.ActedAt = now;

                var nextStep = steps.FirstOrDefault(s => s.StepNo > currentStepEntity.StepNo);
                if (nextStep != null)
                {
                    // 流转下一节点前再次确认下一级有可审批人（防止中途账号被停用导致死单）
                    var nextApproverIds = await WorkflowNotify.GetEligibleApproverIdsAsync(db, nextStep.ApproverRole, claim.DepartmentId, claim.UserId);
                    if (nextApproverIds.Count == 0)
                        throw new BusinessException($"下一级审批角色【{EnumLabels.RoleLabel(nextStep.ApproverRole)}】当前无可用审批人员（账号可能已被停用），暂无法流转，请联系管理员");

                    claim.CurrentStep = nextStep.StepNo;
                    claim.CurrentApproverRole = nextStep.ApproverRole;
                    claim.UpdatedAt = now;
                    claim.Version++;

                    WorkflowNotify.AddNotifications(
                        db,
                        nextApproverIds,
                        "新的报销单待审批",
                        $"{user.RealName} 已审批通过报销单「{claim.Title}」（单号 {claim.ClaimNo}），现流转至您所在的【{EnumLabels.RoleLabel(nextStep.ApproverRole)}】节点审批。",
                        claimId,
                        now);
                }
                else
                {
                    // 终审通过 -> 待打款：通知申请人 + 所有启用的财务用户（复核与打款）
                    claim.Status = ClaimStatus.PendingPayment;
                    claim.CurrentApproverRole = null;
                    claim.UpdatedAt = now;
                    claim.Version++;

                    var financeIds = await db.Users.AsNoTracking()
                        .Where(u => u.IsActive && u.Role == UserRole.Finance)
                        .Select(u => u.Id)
                        .ToListAsync();

                    WorkflowNotify.AddNotifications(
                        db,
                        financeIds,
                        "报销单审批完成，待财务打款",
                        $"报销单「{claim.Title}」（单号 {claim.ClaimNo}，金额 ¥{claim.TotalAmount:F2}）已完成全部审批，请财务复核票据与附件并安排打款。",
                        claimId,
                        now);

                    WorkflowNotify.AddNotifications(
                        db,
                        new[] { claim.UserId },
                        "报销审批已全部通过",
                        $"恭喜，您的报销单「{claim.Title}」（单号 {claim.ClaimNo}，金额 ¥{claim.TotalAmount:F2}）已全部审批通过，进入财务待打款环节。",
                        claimId,
                        now);
                }
            }

            await db.SaveChangesAsync();
            await tx.CommitAsync();
        }
        catch (DbUpdateConcurrencyException)
        {
            throw new BusinessException("该单据刚被其他人处理（并发冲突），本次操作已取消，请刷新后重试", 409);
        }
        catch (DbUpdateException ex) when (DbExceptionHelper.IsDuplicateKey(ex))
        {
            throw new BusinessException("当前节点已存在审批记录，请勿重复提交审批", 409);
        }
        catch (Exception ex) when (DbExceptionHelper.IsDeadlockOrLockTimeout(ex))
        {
            throw new BusinessException("该单据正被其他操作处理，本次审批未生效，请刷新后重试", 409);
        }

        return await claimService.GetDetailAsync(userId, claimId);
    }

    private async Task<User> GetActiveUserAsync(int userId)
    {
        var user = await db.Users.AsNoTracking().FirstOrDefaultAsync(u => u.Id == userId)
            ?? throw new BusinessException("当前用户不存在", 401);
        if (!user.IsActive)
            throw new BusinessException("当前账号已被停用", 401);
        return user;
    }
}
