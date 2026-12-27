using ExpenseApi.Common;
using ExpenseApi.Data;
using ExpenseApi.DTOs;
using ExpenseApi.Models;
using Microsoft.EntityFrameworkCore;

namespace ExpenseApi.Services;

public interface IAuditService
{
    Task<List<AuditClaimDto>> GetClaimsAsync(int userId);
    Task<ClaimDetailDto> SubmitAuditAsync(int userId, int claimId, SubmitAuditRequest request);
}

/// <summary>
/// 事后稽核：对已打款归档（Completed）的单据进行抽查复核。
/// - 稽核通过：状态保持 Completed，仅追加一条超出当前轮审批链的审计记录并通知申请人。
/// - 造假驳回：状态转为 AuditRejected（终态，不可重提），释放部门预算占用、但发票号继续占用防重复报销，
///   从统计报表中剔除，写入审计记录并通知申请人及财务配合追回。
/// 稽核记录复用 ApprovalRecords：StepNo = 当前轮最大节点/记录序号 + 1，Comment 以“事后稽核”开头。
/// </summary>
public class AuditService(AppDbContext db, IClaimService claimService) : IAuditService
{
    private const string AuditCommentPrefix = "事后稽核";

    public async Task<List<AuditClaimDto>> GetClaimsAsync(int userId)
    {
        var auditor = await GetActiveAuditorAsync(userId);

        // 稽核回避：本人提交的单据不进入本人的稽核待办列表
        var claims = await db.ExpenseClaims.AsNoTracking()
            .Where(c => (c.Status == ClaimStatus.Completed || c.Status == ClaimStatus.AuditRejected)
                && c.UserId != auditor.Id)
            .Select(c => new
            {
                c.Id,
                c.ClaimNo,
                c.Title,
                ApplicantName = c.Applicant.RealName,
                DepartmentName = c.Department.Name,
                c.TotalAmount,
                c.Status,
                c.BudgetMonth,
                c.SubmittedAt,
                c.CompletedAt,
                c.UpdatedAt,
                c.Version,
                c.CurrentRound
            })
            .ToListAsync();

        var claimIds = claims.Select(c => c.Id).ToList();
        var stepRows = await db.ClaimApprovalSteps.AsNoTracking()
            .Where(s => claimIds.Contains(s.ClaimId))
            .Select(s => new { s.ClaimId, s.Round, s.StepNo })
            .ToListAsync();

        var auditRows = await db.ApprovalRecords.AsNoTracking()
            .Where(r => claimIds.Contains(r.ClaimId) && r.Comment.StartsWith(AuditCommentPrefix))
            .Select(r => new
            {
                r.Id,
                r.ClaimId,
                r.Round,
                r.StepNo,
                r.ApproverId,
                r.Action,
                r.Comment,
                r.CreatedAt
            })
            .ToListAsync();

        var auditorIds = auditRows.Select(r => r.ApproverId).Distinct().ToList();
        var auditorNames = await db.Users.AsNoTracking()
            .Where(u => auditorIds.Contains(u.Id))
            .ToDictionaryAsync(u => u.Id, u => u.RealName);

        var items = new List<AuditClaimDto>(claims.Count);
        foreach (var c in claims)
        {
            var snapshotMax = stepRows
                .Where(s => s.ClaimId == c.Id && s.Round == c.CurrentRound)
                .Select(s => s.StepNo)
                .DefaultIfEmpty(0)
                .Max();

            var audit = auditRows
                .Where(r => r.ClaimId == c.Id && r.Round == c.CurrentRound && r.StepNo > snapshotMax)
                .OrderByDescending(r => r.StepNo)
                .FirstOrDefault();

            string auditStatus;
            string auditStatusLabel;
            if (c.Status == ClaimStatus.AuditRejected)
            {
                auditStatus = "Rejected";
                auditStatusLabel = "造假驳回";
            }
            else if (audit != null)
            {
                auditStatus = audit.Action == ApprovalActionType.Approved ? "Passed" : "Rejected";
                auditStatusLabel = audit.Action == ApprovalActionType.Approved ? "已稽核通过" : "造假驳回";
            }
            else
            {
                auditStatus = "Pending";
                auditStatusLabel = "待稽核";
            }

            items.Add(new AuditClaimDto(
                c.Id,
                c.ClaimNo,
                c.Title,
                c.ApplicantName,
                c.DepartmentName,
                c.TotalAmount,
                c.Status.ToString(),
                EnumLabels.StatusLabel(c.Status),
                c.BudgetMonth,
                c.SubmittedAt,
                c.CompletedAt,
                c.UpdatedAt,
                c.Version,
                auditStatus,
                auditStatusLabel,
                audit?.Comment,
                audit?.CreatedAt,
                audit != null ? auditorNames.GetValueOrDefault(audit.ApproverId) : null));
        }

        // 待稽核优先，其次造假驳回，再已稽核通过；同组按归档/更新时间倒序
        return items
            .OrderBy(i => i.AuditStatus switch { "Pending" => 0, "Rejected" => 1, _ => 2 })
            .ThenByDescending(i => i.CompletedAt ?? i.UpdatedAt)
            .ThenByDescending(i => i.Id)
            .ToList();
    }

    public async Task<ClaimDetailDto> SubmitAuditAsync(int userId, int claimId, SubmitAuditRequest request)
    {
        var user =         await GetActiveAuditorAsync(userId);
        if (!request.Result.HasValue)
            throw new BusinessException("稽核结论不能为空");
        if (!Enum.IsDefined(typeof(AuditResult), request.Result.Value))
            throw new BusinessException("稽核结论不合法，仅支持通过或造假驳回");

        var passed = request.Result.Value == AuditResult.Passed;
        var comment = (request.Comment ?? string.Empty).Trim();
        if (!passed && comment.Length == 0)
            throw new BusinessException("认定造假驳回时必须填写具体稽核意见（说明造假情形与依据）");
        if (comment.Length > 500)
            throw new BusinessException("稽核意见不能超过 500 字");

        await using var tx = await db.Database.BeginTransactionAsync();
        try
        {
            var claim = await db.ExpenseClaims
                .FromSqlInterpolated($"SELECT * FROM ExpenseClaims WHERE Id = {claimId} FOR UPDATE")
                .FirstOrDefaultAsync()
                ?? throw new BusinessException("报销单不存在", 404);

            if (claim.Status == ClaimStatus.AuditRejected)
                throw new BusinessException("该单据已被事后稽核认定造假并驳回，不可再次稽核");
            if (claim.Status != ClaimStatus.Completed)
                throw new BusinessException($"仅「已完成」的归档单据可执行事后稽核，当前状态为「{EnumLabels.StatusLabel(claim.Status)}」");
            if (claim.Version != request.Version)
                throw new BusinessException("该单据刚被其他人处理，请刷新后重试", 409);
            if (claim.UserId == userId)
                throw new BusinessException("不能对本人提交的报销单执行事后稽核（稽核回避）", 403);

            var snapshotMax = await db.ClaimApprovalSteps
                .Where(s => s.ClaimId == claimId && s.Round == claim.CurrentRound)
                .MaxAsync(s => (int?)s.StepNo) ?? 0;
            var hasAudit = await db.ApprovalRecords.AnyAsync(r =>
                r.ClaimId == claimId && r.Round == claim.CurrentRound && r.StepNo > snapshotMax);
            if (hasAudit)
                throw new BusinessException("该单据已完成事后稽核，无需重复稽核");

            var recordMax = await db.ApprovalRecords
                .Where(r => r.ClaimId == claimId && r.Round == claim.CurrentRound)
                .MaxAsync(r => (int?)r.StepNo) ?? snapshotMax;
            var recordStep = Math.Max(snapshotMax, recordMax) + 1;

            var now = DateTime.Now;
            var recordComment = passed
                ? (comment.Length > 0 ? $"{AuditCommentPrefix}通过：{comment}" : $"{AuditCommentPrefix}通过")
                : $"{AuditCommentPrefix}认定造假驳回：{comment}";
            if (recordComment.Length > 500) recordComment = recordComment[..500];

            db.ApprovalRecords.Add(new ApprovalRecord
            {
                ClaimId = claimId,
                Round = claim.CurrentRound,
                StepNo = recordStep,
                ApproverId = userId,
                ApproverRole = user.Role,
                Action = passed ? ApprovalActionType.Approved : ApprovalActionType.Rejected,
                Comment = recordComment,
                CreatedAt = now
            });

            claim.UpdatedAt = now;
            claim.Version++;
            claim.CurrentApproverRole = null;

            if (passed)
            {
                WorkflowNotify.AddNotifications(
                    db,
                    new[] { claim.UserId },
                    "事后稽核通过",
                    $"您的报销单「{claim.Title}」（单号 {claim.ClaimNo}，金额 ¥{claim.TotalAmount:F2}）已通过事后稽核，归档继续有效。{(comment.Length > 0 ? $"稽核意见：{comment}" : string.Empty)}",
                    claimId,
                    now);
            }
            else
            {
                claim.Status = ClaimStatus.AuditRejected;
                // CompletedAt 保留原始打款归档时间作为审计凭据
                var applicantName = await db.Users.AsNoTracking()
                    .Where(u => u.Id == claim.UserId)
                    .Select(u => u.RealName)
                    .FirstOrDefaultAsync() ?? "申请人";
                WorkflowNotify.AddNotifications(
                    db,
                    new[] { claim.UserId },
                    "事后稽核认定造假，报销已驳回",
                    $"您的报销单「{claim.Title}」（单号 {claim.ClaimNo}，金额 ¥{claim.TotalAmount:F2}）经事后稽核认定存在造假并驳回：{comment}。单据已转为「已稽核驳回」终态，不可修改或重新提交；预算占用已释放、发票号继续锁定防止重复报销，请配合追回已支付款项。",
                    claimId,
                    now);

                var financeIds = await db.Users.AsNoTracking()
                    .Where(u => u.IsActive && u.Role == UserRole.Finance && u.Id != userId)
                    .Select(u => u.Id)
                    .ToListAsync();
                WorkflowNotify.AddNotifications(
                    db,
                    financeIds,
                    "事后稽核造假驳回，需跟进追回",
                    $"报销单「{claim.Title}」（单号 {claim.ClaimNo}，申请人 {applicantName}，金额 ¥{claim.TotalAmount:F2}）经事后稽核认定造假并驳回：{comment}。预算占用已释放、发票号已锁定，请配合追回已支付款项。",
                    claimId,
                    now);
            }

            await db.SaveChangesAsync();
            await tx.CommitAsync();
        }
        catch (DbUpdateConcurrencyException)
        {
            throw new BusinessException("该单据刚被其他人处理，本次稽核未生效，请刷新后重试", 409);
        }
        catch (DbUpdateException ex) when (DbExceptionHelper.IsDuplicateKey(ex))
        {
            throw new BusinessException("该单据刚完成稽核，请刷新后重试", 409);
        }
        catch (Exception ex) when (DbExceptionHelper.IsDeadlockOrLockTimeout(ex))
        {
            throw new BusinessException("该单据正被其他操作处理，本次稽核未生效，请刷新后重试", 409);
        }

        return await claimService.GetDetailAsync(userId, claimId);
    }

    private async Task<User> GetActiveAuditorAsync(int userId)
    {
        var user = await db.Users.AsNoTracking().FirstOrDefaultAsync(u => u.Id == userId)
            ?? throw new BusinessException("当前用户不存在", 401);
        if (!user.IsActive)
            throw new BusinessException("当前账号已被停用", 401);
        if (user.Role is not (UserRole.Admin or UserRole.Finance))
            throw new BusinessException("仅财务或系统管理员可执行事后稽核", 403);
        return user;
    }
}
