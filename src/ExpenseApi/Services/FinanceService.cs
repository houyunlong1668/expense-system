using ExpenseApi.Common;
using ExpenseApi.Data;
using ExpenseApi.DTOs;
using ExpenseApi.Models;
using Microsoft.EntityFrameworkCore;

namespace ExpenseApi.Services;

public interface IFinanceService
{
    Task<List<ClaimSummaryDto>> GetPendingPaymentsAsync(int userId);
    Task<ClaimDetailDto> ConfirmPaymentAsync(int userId, int claimId, ConfirmPaymentRequest request);
    Task<ClaimDetailDto> RejectPaymentAsync(int userId, int claimId, RejectPaymentRequest request);
}

public class FinanceService(AppDbContext db, IClaimService claimService) : IFinanceService
{
    public async Task<List<ClaimSummaryDto>> GetPendingPaymentsAsync(int userId)
    {
        var user = await GetActiveFinanceUserAsync(userId);
        _ = user;

        var query = db.ExpenseClaims
            .AsNoTracking()
            .Where(c => c.Status == ClaimStatus.PendingPayment);

        return await ClaimSummaryMapping.ToSummaryListAsync(query, orderBySubmittedAt: true);
    }

    public async Task<ClaimDetailDto> ConfirmPaymentAsync(int userId, int claimId, ConfirmPaymentRequest request)
    {
        var user = await GetActiveFinanceUserAsync(userId);
        _ = user;

        await using var tx = await db.Database.BeginTransactionAsync();
        try
        {
            // 锁定单据主表行，串行化并发确认打款，后到请求在状态检查处明确返回 409
            var claim = await db.ExpenseClaims
                .FromSqlInterpolated($"SELECT * FROM ExpenseClaims WHERE Id = {claimId} FOR UPDATE")
                .FirstOrDefaultAsync()
                ?? throw new BusinessException("报销单不存在", 404);

            if (claim.Status != ClaimStatus.PendingPayment)
                throw new BusinessException($"仅「待打款」状态的单据可确认打款，当前状态为「{EnumLabels.StatusLabel(claim.Status)}」");
            if (claim.Version != request.Version)
                throw new BusinessException("该单据刚被其他人处理，请刷新后重试", 409);
            await EnsureNotSelfPaymentAsync(claim, userId);

            var now = DateTime.Now;
            claim.Status = ClaimStatus.Completed;
            claim.CompletedAt = now;
            claim.UpdatedAt = now;
            claim.Version++;

            WorkflowNotify.AddNotifications(
                db,
                new[] { claim.UserId },
                "报销款已发放（单据完成）",
                $"您的报销单「{claim.Title}」（单号 {claim.ClaimNo}，金额 ¥{claim.TotalAmount:F2}）已由财务确认打款，单据已完成归档。",
                claimId,
                now);

            await db.SaveChangesAsync();
            await tx.CommitAsync();
        }
        catch (DbUpdateConcurrencyException)
        {
            throw new BusinessException("该单据刚被其他人处理，本次打款已取消，请刷新后重试", 409);
        }
        catch (Exception ex) when (DbExceptionHelper.IsDeadlockOrLockTimeout(ex))
        {
            throw new BusinessException("该单据正被其他操作处理，本次打款未生效，请刷新后重试", 409);
        }

        return await claimService.GetDetailAsync(userId, claimId);
    }

    public async Task<ClaimDetailDto> RejectPaymentAsync(int userId, int claimId, RejectPaymentRequest request)
    {
        var user = await GetActiveFinanceUserAsync(userId);
        var reason = (request.Comment ?? string.Empty).Trim();
        if (reason.Length == 0)
            throw new BusinessException("请填写拒绝打款原因，便于申请人修改后重新提交");
        if (reason.Length > 500)
            throw new BusinessException("拒绝打款原因不能超过 500 字");

        await using var tx = await db.Database.BeginTransactionAsync();
        try
        {
            // 与确认打款使用同一行锁，保证“确认/拒绝”并发时只可能有一个生效
            var claim = await db.ExpenseClaims
                .FromSqlInterpolated($"SELECT * FROM ExpenseClaims WHERE Id = {claimId} FOR UPDATE")
                .FirstOrDefaultAsync()
                ?? throw new BusinessException("报销单不存在", 404);

            if (claim.Status != ClaimStatus.PendingPayment)
                throw new BusinessException($"仅「待打款」状态的单据可执行拒绝打款，当前状态为「{EnumLabels.StatusLabel(claim.Status)}」");
            if (claim.Version != request.Version)
                throw new BusinessException("该单据刚被其他人处理，请刷新后重试", 409);
            await EnsureNotSelfPaymentAsync(claim, userId);

            var maxStep = await db.ClaimApprovalSteps
                .Where(s => s.ClaimId == claimId && s.Round == claim.CurrentRound)
                .MaxAsync(s => (int?)s.StepNo) ?? 0;
            var maxRecordStep = await db.ApprovalRecords
                .Where(r => r.ClaimId == claimId && r.Round == claim.CurrentRound)
                .MaxAsync(r => (int?)r.StepNo) ?? 0;
            var recordStep = Math.Max(maxStep, maxRecordStep) + 1;

            var now = DateTime.Now;
            claim.Status = ClaimStatus.Rejected;
            claim.CurrentApproverRole = null;
            claim.CompletedAt = null;
            claim.UpdatedAt = now;
            claim.Version++;

            var recordComment = $"财务打款复核退回：{reason}";
            if (recordComment.Length > 500) recordComment = recordComment[..500];
            db.ApprovalRecords.Add(new ApprovalRecord
            {
                ClaimId = claimId,
                Round = claim.CurrentRound,
                StepNo = recordStep,
                ApproverId = userId,
                ApproverRole = UserRole.Finance,
                Action = ApprovalActionType.Rejected,
                Comment = recordComment,
                CreatedAt = now
            });

            WorkflowNotify.AddNotifications(
                db,
                new[] { claim.UserId },
                "财务拒绝打款，单据已退回修改",
                $"您的报销单「{claim.Title}」（单号 {claim.ClaimNo}，金额 ¥{claim.TotalAmount:F2}）在财务打款复核阶段被退回：{reason}。单据状态为「已驳回」，预算与发票占用已释放，请修改明细/附件后重新提交。",
                claimId,
                now);

            await db.SaveChangesAsync();
            await tx.CommitAsync();
        }
        catch (DbUpdateConcurrencyException)
        {
            throw new BusinessException("该单据刚被其他人处理，本次拒绝打款未生效，请刷新后重试", 409);
        }
        catch (DbUpdateException ex) when (DbExceptionHelper.IsDuplicateKey(ex))
        {
            throw new BusinessException("该单据刚被处理过，请刷新后重试", 409);
        }
        catch (Exception ex) when (DbExceptionHelper.IsDeadlockOrLockTimeout(ex))
        {
            throw new BusinessException("该单据正被其他操作处理，本次拒绝打款未生效，请刷新后重试", 409);
        }

        return await claimService.GetDetailAsync(userId, claimId);
    }

    /// <summary>
    /// 财务本人回避：存在其他启用财务人员时，禁止复核/打款/退回本人提交的单据；
    /// 仅配置单一财务账号的演示环境保留本人处理能力，避免单据进入待打款后无人可办。
    /// </summary>
    private async Task EnsureNotSelfPaymentAsync(ExpenseClaim claim, int userId)
    {
        if (claim.UserId != userId) return;
        var hasOtherFinance = await db.Users.AsNoTracking()
            .AnyAsync(u => u.IsActive && u.Role == UserRole.Finance && u.Id != userId);
        if (hasOtherFinance)
            throw new BusinessException("不能复核或打款本人提交的报销单，请转交其他财务人员处理（财务回避）", 403);
    }

    private async Task<User> GetActiveFinanceUserAsync(int userId)
    {
        var user = await db.Users.AsNoTracking().FirstOrDefaultAsync(u => u.Id == userId)
            ?? throw new BusinessException("当前用户不存在", 401);
        if (!user.IsActive)
            throw new BusinessException("当前账号已被停用", 401);
        if (user.Role != UserRole.Finance)
            throw new BusinessException("仅财务人员可执行打款复核、确认打款或拒绝打款操作", 403);
        return user;
    }
}
