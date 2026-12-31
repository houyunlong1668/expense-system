using System.Data;
using ExpenseApi.Common;
using ExpenseApi.Data;
using ExpenseApi.DTOs;
using ExpenseApi.Models;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace ExpenseApi.Services;

public interface IClaimService
{
    Task<List<ClaimSummaryDto>> GetMyClaimsAsync(int userId);
    Task<ClaimDetailDto> GetDetailAsync(int userId, int claimId);
    Task<ClaimDetailDto> CreateDraftAsync(int userId, CreateDraftRequest request);
    Task<ClaimDetailDto> UpdateClaimAsync(int userId, int claimId, UpdateClaimRequest request);
    Task DeleteDraftAsync(int userId, int claimId);
    Task<ClaimDetailDto> VoidClaimAsync(int userId, int claimId);
    Task<ClaimDetailDto> SubmitAsync(int userId, int claimId);
    Task<ClaimDetailDto> WithdrawAsync(int userId, int claimId);
    Task<List<InvoiceConflictDto>> CheckInvoiceConflictsAsync(int userId, CheckInvoiceRequest request);
}

public class ClaimService(AppDbContext db, IWebHostEnvironment env, IConfiguration config) : IClaimService
{
    public async Task<List<ClaimSummaryDto>> GetMyClaimsAsync(int userId)
    {
        var claims = await db.ExpenseClaims
            .AsNoTracking()
            .Where(c => c.UserId == userId) // 数据隔离：仅查询本人的单据
            .OrderByDescending(c => c.CreatedAt)
            .ThenByDescending(c => c.Id)
            .Select(c => new
            {
                c.Id, c.ClaimNo, c.Title, c.TotalAmount, c.TotalTaxAmount,
                c.Status, c.CurrentStep, c.CurrentRound,
                ApplicantName = c.Applicant.RealName,
                DepartmentName = c.Department.Name,
                CategoryName = c.Category.Name,
                ItemCount = c.Items.Count,
                c.CreatedAt, c.SubmittedAt
            })
            .ToListAsync();

        return claims.Select(c => new ClaimSummaryDto(
            c.Id, c.ClaimNo, c.Title, c.TotalAmount, c.TotalTaxAmount,
            c.Status.ToString(), EnumLabels.StatusLabel(c.Status), c.CurrentStep, c.CurrentRound,
            c.ApplicantName, c.DepartmentName, c.CategoryName,
            c.ItemCount, c.CreatedAt, c.SubmittedAt)).ToList();
    }

    public async Task<ClaimDetailDto> GetDetailAsync(int userId, int claimId)
    {
        var currentUser = await GetActiveUserAsync(userId);
        var claim = await db.ExpenseClaims.AsNoTracking().FirstOrDefaultAsync(c => c.Id == claimId)
            ?? throw new BusinessException("报销单不存在", 404);

        if (!ClaimAccess.CanView(currentUser, claim))
            throw new BusinessException("无权查看该报销单", 403);

        return await BuildDetailDtoAsync(claimId);
    }

    public async Task<ClaimDetailDto> CreateDraftAsync(int userId, CreateDraftRequest request)
    {
        var user = await GetActiveUserAsync(userId);
        EnsureBusinessApplicant(user);

        var title = NormalizeTitle(request.Title);
        var (items, totalAmount, totalTaxAmount) = await ValidateAndBuildItemsAsync(request.CategoryId, request.Items);

        var now = DateTime.Now;
        var claim = new ExpenseClaim
        {
            ClaimNo = string.Empty,
            Title = title,
            UserId = userId,
            DepartmentId = user.DepartmentId,
            CategoryId = request.CategoryId,
            TotalAmount = totalAmount,
            TotalTaxAmount = totalTaxAmount,
            Status = ClaimStatus.Draft,
            CurrentStep = 0,
            CurrentRound = 1,
            Version = 1,
            Remark = request.Remark?.Trim(),
            CreatedAt = now,
            UpdatedAt = now,
            Items = items
        };

        db.ExpenseClaims.Add(claim);
        // 单号并发生成防冲突：新建单据时唯一索引只有 ClaimNo，捕获 MySQL 1062 后重算最大序号重试
        const int maxAttempts = 3;
        for (var attempt = 1; ; attempt++)
        {
            claim.ClaimNo = await GenerateClaimNoAsync(now);
            try
            {
                await db.SaveChangesAsync();
                break;
            }
            catch (DbUpdateException ex) when (DbExceptionHelper.IsDuplicateKey(ex) && attempt < maxAttempts)
            {
                // 其他并发请求抢先占用了该序号，EF 仍保持 Added 跟踪状态，换号重试即可
            }
        }

        return await BuildDetailDtoAsync(claim.Id);
    }

    public async Task<ClaimDetailDto> UpdateClaimAsync(int userId, int claimId, UpdateClaimRequest request)
    {
        var user = await GetActiveUserAsync(userId);
        EnsureBusinessApplicant(user);

        var claim = await db.ExpenseClaims.Include(c => c.Items).FirstOrDefaultAsync(c => c.Id == claimId)
            ?? throw new BusinessException("报销单不存在", 404);

        if (claim.UserId != userId)
            throw new BusinessException("只能修改本人的报销单", 403);
        if (!ClaimStatusSets.IsEditable(claim.Status))
            throw new BusinessException("当前状态不允许修改明细（仅草稿、已驳回、已撤回状态可修改）");
        if (claim.Version != request.Version)
            throw new BusinessException("该单据已被修改，请刷新页面获取最新内容后再保存", 409);

        var title = NormalizeTitle(request.Title);
        var (items, totalAmount, totalTaxAmount) = await ValidateAndBuildItemsAsync(request.CategoryId, request.Items);

        // 明细采用“删除旧明细 + 插入新明细”的方式全量替换，确保主表汇总与明细永远一致
        db.ExpenseItems.RemoveRange(claim.Items.ToList());
        foreach (var item in items)
        {
            item.ClaimId = claimId;
            db.ExpenseItems.Add(item);
        }

        // 同步申请人当前所属部门：管理员调岗后，修改/重提的单据按新部门占用预算并交由新部门主管审批
        claim.DepartmentId = user.DepartmentId;
        claim.Title = title;
        claim.CategoryId = request.CategoryId;
        claim.Remark = request.Remark?.Trim();
        claim.TotalAmount = totalAmount;
        claim.TotalTaxAmount = totalTaxAmount;
        claim.UpdatedAt = DateTime.Now;
        claim.Version++;

        // 若并发修改触发 Version 冲突，DbUpdateConcurrencyException 由全局中间件统一转为 409
        await db.SaveChangesAsync();

        return await BuildDetailDtoAsync(claimId);
    }

    public async Task DeleteDraftAsync(int userId, int claimId)
    {
        var user = await GetActiveUserAsync(userId);
        EnsureBusinessApplicant(user);

        var claim = await db.ExpenseClaims
            .Include(c => c.Items)
            .Include(c => c.Attachments)
            .FirstOrDefaultAsync(c => c.Id == claimId)
            ?? throw new BusinessException("报销单不存在", 404);

        if (claim.UserId != userId)
            throw new BusinessException("只能删除本人的报销单", 403);
        if (claim.Status != ClaimStatus.Draft)
            throw new BusinessException("仅草稿状态可直接删除；已驳回或已撤回的单据请使用作废");

        // 先记录附件相对路径，数据库删除成功后再清理磁盘文件，避免留下孤儿文件
        var storedAttachmentPaths = claim.Attachments.Select(a => a.FilePath).ToList();

        db.ExpenseClaims.Remove(claim);
        await db.SaveChangesAsync();

        if (storedAttachmentPaths.Count > 0)
            DeleteStoredAttachmentFiles(storedAttachmentPaths);
    }

    private void DeleteStoredAttachmentFiles(IEnumerable<string> relativePaths)
    {
        var uploadRoot = config["FileStorage:UploadRoot"] ?? "uploads";
        var rootAbs = Path.GetFullPath(Path.Combine(env.ContentRootPath, uploadRoot));
        foreach (var relative in relativePaths)
        {
            var fullPath = Path.GetFullPath(Path.Combine(rootAbs, relative.Replace('/', Path.DirectorySeparatorChar)));
            if (!fullPath.StartsWith(rootAbs + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
                continue;
            if (!System.IO.File.Exists(fullPath)) continue;
            try { System.IO.File.Delete(fullPath); } catch { /* 文件被占用时忽略，数据库记录已删除 */ }
        }
    }

    public async Task<ClaimDetailDto> VoidClaimAsync(int userId, int claimId)
    {
        var user = await GetActiveUserAsync(userId);
        EnsureBusinessApplicant(user);

        var claim = await db.ExpenseClaims.FirstOrDefaultAsync(c => c.Id == claimId)
            ?? throw new BusinessException("报销单不存在", 404);

        if (claim.UserId != userId)
            throw new BusinessException("只能作废本人的报销单", 403);
        if (claim.Status is not (ClaimStatus.Rejected or ClaimStatus.Withdrawn))
            throw new BusinessException("仅已驳回或已撤回状态的单据可作废");

        claim.Status = ClaimStatus.Cancelled;
        claim.CurrentApproverRole = null;
        claim.UpdatedAt = DateTime.Now;
        claim.Version++;

        await db.SaveChangesAsync();
        return await BuildDetailDtoAsync(claimId);
    }

    public async Task<List<InvoiceConflictDto>> CheckInvoiceConflictsAsync(int userId, CheckInvoiceRequest request)
    {
        _ = await GetActiveUserAsync(userId);

        var invoiceNos = (request.InvoiceNos ?? new List<string>())
            .Select(n => (n ?? string.Empty).Trim().ToUpperInvariant())
            .Where(n => n.Length > 0)
            .Distinct()
            .Take(50)
            .ToList();

        if (invoiceNos.Count == 0)
            return new List<InvoiceConflictDto>();

        // 只统计占用发票号的状态（审批中/待打款/已完成/事后稽核驳回），草稿、驳回、撤回、作废均不算占用；
        // 事后稽核造假驳回后仍锁定发票号，防止同一虚假发票被再次提交。
        // 只返回发票号与占用单数，不向普通员工泄露他人单据的申请人和单号。
        var conflicts = await db.ExpenseItems
            .AsNoTracking()
            .Where(i => invoiceNos.Contains(i.InvoiceNo))
            .Join(
                db.ExpenseClaims.Where(c =>
                    c.Status == ClaimStatus.PendingApproval ||
                    c.Status == ClaimStatus.PendingPayment ||
                    c.Status == ClaimStatus.Completed ||
                    c.Status == ClaimStatus.AuditRejected),
                i => i.ClaimId,
                c => c.Id,
                (i, c) => new { i.InvoiceNo })
            .GroupBy(x => x.InvoiceNo)
            .Select(g => new { InvoiceNo = g.Key, ActiveClaimCount = g.Count() })
            .ToListAsync();

        return conflicts.Select(c => new InvoiceConflictDto(c.InvoiceNo, c.ActiveClaimCount)).ToList();
    }

    /// <summary>
    /// 提交 / 重新提交审批（草稿首次提交 Round 保持 1，驳回或撤回后重提 Round + 1 并重新匹配快照）。
    /// 事务顺序：锁定当月预算行 -> 重新读取单据最新状态 -> 预算校验 -> 跨单发票查重 -> 规则匹配与审批人预检 -> 生成快照与通知。
    /// </summary>
    public async Task<ClaimDetailDto> SubmitAsync(int userId, int claimId)
    {
        var user = await GetActiveUserAsync(userId);
        EnsureBusinessApplicant(user);

        await using var tx = await db.Database.BeginTransactionAsync();
        var now = DateTime.Now;
        var month = now.ToString("yyyy-MM");

        // 1. 锁定当月所有部门的预算行（ORDER BY Id 固定加锁顺序避免死锁），将本月提交串行化。
        //    行锁随事务提交/回滚自动释放，不存在命名锁连接池泄漏问题；同时防住跨部门同发票并发双过查重。
        var deptBudgets = await LockMonthlyBudgetsAsync(month);

        // 2. 在获得预算锁之后再锁定单据主表行并加载明细，串行化同一单据的提交/撤回/审批，避免相互覆盖状态
        var claim = await db.ExpenseClaims
            .FromSqlInterpolated($"SELECT * FROM ExpenseClaims WHERE Id = {claimId} FOR UPDATE")
            .FirstOrDefaultAsync()
            ?? throw new BusinessException("报销单不存在", 404);
        await db.Entry(claim).Collection(c => c.Items).LoadAsync();

        if (claim.UserId != userId)
            throw new BusinessException("只能提交本人的报销单", 403);
        if (!ClaimStatusSets.IsEditable(claim.Status))
            throw new BusinessException($"单据当前状态为「{EnumLabels.StatusLabel(claim.Status)}」，不允许提交审批");
        if (claim.Items.Count == 0)
            throw new BusinessException("报销明细为空，请先完善发票明细再提交");

        // 同步申请人当前所属部门：提交/重提的预算校验、预算占用、审批人预检与审批归属统一使用该部门，
        // 避免管理员调岗后出现“按新部门校验预算、占用记在旧部门、通知新部门主管却由旧部门主管审批”的错配
        claim.DepartmentId = user.DepartmentId;
        var departmentId = claim.DepartmentId;

        if (!deptBudgets.TryGetValue(departmentId, out var budgetAmount) || budgetAmount <= 0)
            throw new BusinessException($"本部门尚未设置 {month} 月度预算额度，请联系财务或管理员配置预算后再提交");

        // 3. 预算占用校验（已用额度只统计 3 种占用状态的单据，排除本单）
        var usedAmount = await db.ExpenseClaims
            .Where(c => c.DepartmentId == departmentId
                && c.BudgetMonth == month
                && c.Id != claimId
                && (c.Status == ClaimStatus.PendingApproval
                    || c.Status == ClaimStatus.PendingPayment
                    || c.Status == ClaimStatus.Completed))
            .SumAsync(c => (decimal?)c.TotalAmount) ?? 0m;

        if (usedAmount + claim.TotalAmount > budgetAmount)
        {
            var remaining = Math.Max(0m, budgetAmount - usedAmount);
            throw new BusinessException(
                $"部门 {month} 预算额度不足，已拦截提交：月度预算 ¥{budgetAmount:F2}，已占用 ¥{usedAmount:F2}，本单金额 ¥{claim.TotalAmount:F2} 超出剩余额度（剩余可用 ¥{remaining:F2}）");
        }

        // 4. 跨单发票强查重（草稿/已驳回/已撤回/已作废均不占用发票号，允许释放后复用）
        var invoiceNos = claim.Items
            .Select(i => i.InvoiceNo.Trim().ToUpperInvariant())
            .Where(s => s.Length > 0)
            .Distinct()
            .ToList();

        var conflicts = await db.ExpenseItems
            .AsNoTracking()
            .Where(i => invoiceNos.Contains(i.InvoiceNo) && i.ClaimId != claimId)
            .Join(
                db.ExpenseClaims.Where(c =>
                    c.Status == ClaimStatus.PendingApproval ||
                    c.Status == ClaimStatus.PendingPayment ||
                    c.Status == ClaimStatus.Completed ||
                    c.Status == ClaimStatus.AuditRejected),
                i => i.ClaimId,
                c => c.Id,
                (i, c) => new { InvoiceNo = i.InvoiceNo, ClaimNo = c.ClaimNo })
            .Distinct()
            .ToListAsync();

        if (conflicts.Count > 0)
        {
            var dupInvoices = string.Join("、", conflicts.Select(x => x.InvoiceNo).Distinct().Take(5));
            var dupClaimNos = string.Join("、", conflicts.Select(x => x.ClaimNo).Distinct().Take(5));
            throw new BusinessException($"发票重复报销拦截：发票号码 {dupInvoices} 已在其他有效报销单（单号 {dupClaimNos}）中使用，不能重复提交");
        }

        // 5. 按金额区间匹配启用的规则模板（左闭右开，Priority 小者优先，其次按 Id）
        var candidateGroups = await db.ApprovalRuleGroups
            .AsNoTracking()
            .Include(g => g.Steps)
            .Where(g => g.IsEnabled
                && g.MinAmount <= claim.TotalAmount
                && (g.MaxAmount == null || claim.TotalAmount < g.MaxAmount.Value))
            .ToListAsync();

        var matchedGroup = candidateGroups.OrderBy(g => g.Priority).ThenBy(g => g.Id).FirstOrDefault()
            ?? throw new BusinessException($"未找到适用于金额 ¥{claim.TotalAmount:F2} 的启用审批规则组，请联系管理员检查规则配置");

        var templateSteps = matchedGroup.Steps.OrderBy(s => s.StepNo).ToList();
        if (templateSteps.Count == 0)
            throw new BusinessException($"命中的审批规则组「{matchedGroup.Name}」未配置审批步骤，请联系管理员完善");

        // 6. 预检每一级审批角色合法性与可用审批人（排除自审后仍需有启用账号），杜绝死单
        var firstStepApproverIds = new List<int>();
        var stepRoles = new List<UserRole>();
        var seqNo = 0;
        foreach (var ts in templateSteps)
        {
            seqNo++;
            if (!ClaimStatusSets.ApproverRoles.Contains(ts.ApproverRole))
                throw new BusinessException($"审批规则「{matchedGroup.Name}」的第 {ts.StepNo} 步角色不合法（不能是员工或管理员），请联系管理员修正规则");

            var approverIds = await WorkflowNotify.GetEligibleApproverIdsAsync(db, ts.ApproverRole, departmentId, userId);
            if (approverIds.Count == 0)
                throw new BusinessException($"第 {seqNo} 级审批角色为【{EnumLabels.RoleLabel(ts.ApproverRole)}】，但没有可审批的启用人员（排除您本人后需至少 1 人），请联系管理员配置审批人");

            if (seqNo == 1) firstStepApproverIds = approverIds;
            stepRoles.Add(ts.ApproverRole);
        }

        // 7. 生成新一轮快照（StepNo 连续重排 1..N，历史轮次快照与审批记录永久保留不动）
        var newRound = claim.Status == ClaimStatus.Draft ? 1 : claim.CurrentRound + 1;
        var snapshotSteps = stepRoles.Select((role, idx) => new ClaimApprovalStep
        {
            ClaimId = claimId,
            Round = newRound,
            StepNo = idx + 1,
            ApproverRole = role,
            NodeStatus = ApprovalNodeStatus.Pending
        }).ToList();
        db.ClaimApprovalSteps.AddRange(snapshotSteps);

        // 8. 更新主表状态与预算锁定字段
        claim.Status = ClaimStatus.PendingApproval;
        claim.CurrentRound = newRound;
        claim.CurrentStep = 1;
        claim.CurrentApproverRole = snapshotSteps[0].ApproverRole;
        claim.RuleGroupId = matchedGroup.Id;
        claim.BudgetMonth = month;
        claim.SubmittedAt = now;
        claim.UpdatedAt = now;
        claim.Version++;

        // 9. 写站内通知给第 1 级所有可用审批人（与业务更新同事务提交）
        var roundText = newRound > 1 ? $"（第 {newRound} 轮重新提交）" : string.Empty;
        WorkflowNotify.AddNotifications(
            db,
            firstStepApproverIds,
            "新的报销单待审批",
            $"{user.RealName} 提交了报销单「{claim.Title}」{roundText}（单号 {claim.ClaimNo}，金额 ¥{claim.TotalAmount:F2}），请及时审批。",
            claimId,
            now);

        await db.SaveChangesAsync();
        await tx.CommitAsync();

        return await BuildDetailDtoAsync(claimId);
    }

    /// <summary>申请人主动撤回（PendingApproval -> Withdrawn，非终态可重提）</summary>
    public async Task<ClaimDetailDto> WithdrawAsync(int userId, int claimId)
    {
        var user = await GetActiveUserAsync(userId);

        await using var tx = await db.Database.BeginTransactionAsync();
        try
        {
            // 与审批/提交保持相同加锁顺序：先锁单据主表行，串行化同一单据的审批、撤回与提交
            var claim = await db.ExpenseClaims
                .FromSqlInterpolated($"SELECT * FROM ExpenseClaims WHERE Id = {claimId} FOR UPDATE")
                .FirstOrDefaultAsync()
                ?? throw new BusinessException("报销单不存在", 404);

            if (claim.UserId != userId)
                throw new BusinessException("只能撤回本人提交的报销单", 403);
            if (claim.Status != ClaimStatus.PendingApproval)
                throw new BusinessException($"仅「审批中」状态的单据可以撤回，当前状态为「{EnumLabels.StatusLabel(claim.Status)}」（进入待打款后不可单方撤回）");

            var now = DateTime.Now;
            var currentRound = claim.CurrentRound;
            var prevApproverRole = claim.CurrentApproverRole;

            // 本轮所有未处理节点置为“未审结”（已通过的节点保留 Approved 留痕）
            var pendingSteps = await db.ClaimApprovalSteps
                .Where(s => s.ClaimId == claimId && s.Round == currentRound && s.NodeStatus == ApprovalNodeStatus.Pending)
                .ToListAsync();
            foreach (var s in pendingSteps)
            {
                s.NodeStatus = ApprovalNodeStatus.Skipped;
            }

            claim.Status = ClaimStatus.Withdrawn;
            claim.CurrentApproverRole = null;
            claim.UpdatedAt = now;
            claim.Version++;

            // 通知当前待审节点下可处理的用户“单据已撤回无需审批”（排除申请人本人）
            if (prevApproverRole.HasValue)
            {
                var approverIds = await WorkflowNotify.GetEligibleApproverIdsAsync(db, prevApproverRole.Value, claim.DepartmentId, userId);
                WorkflowNotify.AddNotifications(
                    db,
                    approverIds,
                    "报销单撤回提醒",
                    $"{user.RealName} 已撤回报销单「{claim.Title}」（单号 {claim.ClaimNo}），无需再处理该节点审批。",
                    claimId,
                    now);
            }

            await db.SaveChangesAsync();
            await tx.CommitAsync();
        }
        catch (DbUpdateConcurrencyException)
        {
            throw new BusinessException("该单据刚被其他人处理，本次撤回未生效，请刷新后重试", 409);
        }
        catch (Exception ex) when (DbExceptionHelper.IsDeadlockOrLockTimeout(ex))
        {
            throw new BusinessException("该单据正被其他操作处理，本次撤回未生效，请刷新后重试", 409);
        }

        return await BuildDetailDtoAsync(claimId);
    }

    private async Task<Dictionary<int, decimal>> LockMonthlyBudgetsAsync(string month)
    {
        var conn = db.Database.GetDbConnection();
        if (conn.State != ConnectionState.Open)
            await conn.OpenAsync();

        await using var cmd = conn.CreateCommand();
        cmd.Transaction = db.Database.CurrentTransaction!.GetDbTransaction();
        cmd.CommandText = "SELECT DepartmentId, BudgetAmount FROM DepartmentBudgets WHERE BudgetMonth = @month ORDER BY Id FOR UPDATE";

        var param = cmd.CreateParameter();
        param.ParameterName = "@month";
        param.Value = month;
        cmd.Parameters.Add(param);

        var result = new Dictionary<int, decimal>();
        await using (var reader = await cmd.ExecuteReaderAsync())
        {
            while (await reader.ReadAsync())
            {
                result[reader.GetInt32(0)] = reader.GetDecimal(1);
            }
        }
        return result;
    }

    private async Task<User> GetActiveUserAsync(int userId)
    {
        var user = await db.Users.AsNoTracking().FirstOrDefaultAsync(u => u.Id == userId)
            ?? throw new BusinessException("当前用户不存在", 401);
        if (!user.IsActive)
            throw new BusinessException("当前账号已被停用", 401);
        return user;
    }

    private static void EnsureBusinessApplicant(User user)
    {
        if (user.Role == UserRole.Admin)
            throw new BusinessException("系统管理员角色不办理业务报销", 403);
    }

    private static string NormalizeTitle(string? title)
    {
        var trimmed = (title ?? string.Empty).Trim();
        if (trimmed.Length == 0)
            throw new BusinessException("报销事由标题不能为空或纯空格");
        return trimmed;
    }

    /// <summary>明细与主科目统一校验、规范化与价税分离计算（创建与修改共用同一套口径）</summary>
    private async Task<(List<ExpenseItem> Items, decimal TotalAmount, decimal TotalTaxAmount)> ValidateAndBuildItemsAsync(
        int categoryId, List<ClaimItemRequest>? rawItems)
    {
        if (rawItems == null || rawItems.Count == 0)
            throw new BusinessException("报销明细至少填写一条发票记录");
        if (rawItems.Count > 50)
            throw new BusinessException("单张报销单明细不能超过 50 行");

        var categoryIds = rawItems.Select(i => i.CategoryId).Append(categoryId).Distinct().ToList();
        var validCategories = await db.ExpenseCategories.CountAsync(c => categoryIds.Contains(c.Id) && c.IsEnabled);
        if (validCategories != categoryIds.Count)
            throw new BusinessException("存在无效或已停用的费用科目");

        var today = DateTime.Now.Date;
        var earliestInvoiceDate = today.AddYears(-2);
        var normalizedInvoiceNos = new List<string>(rawItems.Count);

        foreach (var i in rawItems)
        {
            var invoiceNo = (i.InvoiceNo ?? string.Empty).Trim().ToUpperInvariant();
            if (invoiceNo.Length == 0)
                throw new BusinessException("发票号码不能为空或纯空格");
            normalizedInvoiceNos.Add(invoiceNo);

            if (i.InvoiceDate.Date > today)
                throw new BusinessException("开票日期不能晚于当前日期");
            if (i.InvoiceDate.Date < earliestInvoiceDate)
                throw new BusinessException("开票日期距今不能超过 2 年");
        }

        var duplicateInBatch = normalizedInvoiceNos
            .GroupBy(x => x)
            .FirstOrDefault(g => g.Count() > 1)?.Key;
        if (duplicateInBatch != null)
            throw new BusinessException($"同一报销单内发票号码重复：{duplicateInBatch}");

        // 价税分离：税率先按库内 DECIMAL(5,4) 精度舍入到 4 位小数，单行税额再四舍五入到 2 位小数后求和，
        // 保证落库税率与税额使用同一精度口径（避免 5 位以上小数导致重算不一致）
        var items = rawItems.Select(i =>
        {
            var amount = decimal.Round(i.Amount, 2, MidpointRounding.AwayFromZero);
            var taxRate = decimal.Round(i.TaxRate, 4, MidpointRounding.AwayFromZero);
            return new ExpenseItem
            {
                InvoiceNo = i.InvoiceNo.Trim().ToUpperInvariant(),
                InvoiceDate = i.InvoiceDate.Date,
                CategoryId = i.CategoryId,
                Amount = amount,
                TaxRate = taxRate,
                TaxAmount = decimal.Round(amount - amount / (1 + taxRate), 2, MidpointRounding.AwayFromZero),
                Description = i.Description?.Trim() ?? string.Empty
            };
        }).ToList();

        return (items, items.Sum(x => x.Amount), items.Sum(x => x.TaxAmount));
    }

    /// <summary>组装完整详情 DTO：全部使用 AsNoTracking 读取最新落库数据，避免本地跟踪缓存残留</summary>
    private async Task<ClaimDetailDto> BuildDetailDtoAsync(int claimId)
    {
        var claim = await db.ExpenseClaims
            .AsNoTracking()
            .Include(c => c.Applicant)
            .Include(c => c.Department)
            .Include(c => c.Category)
            .Include(c => c.Items)
            .ThenInclude(i => i.Category)
            .FirstAsync(c => c.Id == claimId);

        var attachments = await db.Attachments
            .AsNoTracking()
            .Where(a => a.ClaimId == claimId)
            .OrderByDescending(a => a.UploadedAt)
            .Select(a => new AttachmentInfoDto(a.Id, a.OriginalFileName, a.ContentType, a.FileSize, a.UploadedAt))
            .ToListAsync();

        // 当前轮次审批节点快照（未提交过的草稿为空列表）
        var steps = await db.ClaimApprovalSteps
            .AsNoTracking()
            .Where(s => s.ClaimId == claimId && s.Round == claim.CurrentRound)
            .OrderBy(s => s.StepNo)
            .ToListAsync();

        var stepDtos = steps.Select(s => new ClaimApprovalStepDto(
            s.StepNo,
            s.ApproverRole.ToString(),
            EnumLabels.RoleLabel(s.ApproverRole),
            s.NodeStatus.ToString(),
            EnumLabels.NodeStatusLabel(s.NodeStatus),
            s.ActedBy,
            s.ActedAt)).ToList();

        var records = await db.ApprovalRecords
            .AsNoTracking()
            .Include(r => r.Approver)
            .Where(r => r.ClaimId == claimId)
            .OrderBy(r => r.Round)
            .ThenBy(r => r.StepNo)
            .ThenBy(r => r.Id)
            .ToListAsync();

        var recordDtos = records.Select(r => new ApprovalRecordInfoDto(
            r.Id, r.Round, r.StepNo,
            r.Approver.RealName,
            r.ApproverRole.ToString(), EnumLabels.RoleLabel(r.ApproverRole),
            r.Action.ToString(), EnumLabels.ActionLabel(r.Action),
            r.Comment, r.CreatedAt)).ToList();

        return new ClaimDetailDto(
            claim.Id, claim.ClaimNo, claim.Title, claim.TotalAmount, claim.TotalTaxAmount,
            claim.Status.ToString(), EnumLabels.StatusLabel(claim.Status), claim.CurrentStep, claim.CurrentRound,
            claim.UserId, claim.Applicant.RealName, claim.DepartmentId, claim.Department.Name,
            claim.CategoryId, claim.Category.Name, claim.Remark, claim.BudgetMonth,
            claim.CurrentApproverRole?.ToString(),
            claim.CurrentApproverRole.HasValue ? EnumLabels.RoleLabel(claim.CurrentApproverRole.Value) : null,
            claim.Version, claim.CreatedAt, claim.UpdatedAt, claim.SubmittedAt, claim.CompletedAt,
            claim.Items.OrderBy(i => i.Id).Select(i => new ClaimItemDetailDto(
                i.Id, i.InvoiceNo, i.InvoiceDate, i.CategoryId, i.Category.Name,
                i.Amount, i.TaxRate, i.TaxAmount, i.Description)).ToList(),
            attachments,
            stepDtos,
            recordDtos);
    }

    /// <summary>单号规则：BX + yyyyMMdd + 4位当日序号</summary>
    private async Task<string> GenerateClaimNoAsync(DateTime now)
    {
        var prefix = "BX" + now.ToString("yyyyMMdd");
        var lastNo = await db.ExpenseClaims
            .Where(c => c.ClaimNo.StartsWith(prefix))
            .OrderByDescending(c => c.ClaimNo)
            .Select(c => c.ClaimNo)
            .FirstOrDefaultAsync();

        var seq = 1;
        if (lastNo != null && lastNo.Length >= prefix.Length && int.TryParse(lastNo[prefix.Length..], out var lastSeq))
            seq = lastSeq + 1;

        return $"{prefix}{seq:D4}";
    }
}
