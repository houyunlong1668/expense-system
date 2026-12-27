using System.Globalization;
using ExpenseApi.Common;
using ExpenseApi.Data;
using ExpenseApi.DTOs;
using ExpenseApi.Models;
using Microsoft.EntityFrameworkCore;

namespace ExpenseApi.Services;

public interface IBudgetService
{
    Task<BudgetOverviewDto> GetOverviewAsync(int userId, string? month);
    Task<DepartmentBudgetItemDto> UpsertBudgetAsync(int userId, int departmentId, string? month, UpdateBudgetRequest request);
}

/// <summary>
/// 部门月度预算查询与维护。
/// 已用额度不落冗余字段，实时聚合当月占用状态的报销单；历史月份在途单据仅作展示，不重复占用本月预算。
/// </summary>
public class BudgetService(AppDbContext db) : IBudgetService
{
    public async Task<BudgetOverviewDto> GetOverviewAsync(int userId, string? month)
    {
        var user = await GetActiveUserAsync(userId);
        if (user.Role is not (UserRole.Admin or UserRole.Finance))
            throw new BusinessException("仅系统管理员和财务角色可查看部门预算执行情况", 403);

        var normalizedMonth = NormalizeMonth(month);
        return await BuildOverviewAsync(normalizedMonth);
    }

    public async Task<DepartmentBudgetItemDto> UpsertBudgetAsync(
        int userId, int departmentId, string? month, UpdateBudgetRequest request)
    {
        var user = await GetActiveUserAsync(userId);
        if (user.Role != UserRole.Admin)
            throw new BusinessException("仅系统管理员可维护部门预算额度，财务角色仅可查看", 403);

        var normalizedMonth = NormalizeMonth(month);
        var newAmount = decimal.Round(request.BudgetAmount, 2, MidpointRounding.AwayFromZero);

        await using var tx = await db.Database.BeginTransactionAsync();
        try
        {
            // 固定加锁顺序：先锁部门行（串行化同一部门的新增/修改），再锁该部门该月预算行；
            // 提交审批侧只锁预算行、不锁部门行，因此不会形成循环等待。
            var department = await db.Departments
                .FromSqlInterpolated($"SELECT * FROM Departments WHERE Id = {departmentId} FOR UPDATE")
                .FirstOrDefaultAsync()
                ?? throw new BusinessException("部门不存在", 404);

            var budget = await db.DepartmentBudgets
                .FromSqlInterpolated($"SELECT * FROM DepartmentBudgets WHERE DepartmentId = {departmentId} AND BudgetMonth = {normalizedMonth} FOR UPDATE")
                .FirstOrDefaultAsync();

            // 此时已持有部门行与（若存在的）预算行锁，后续普通聚合查询创建的一致性快照能看到并发提交已落库的结果
            var usedAmount = await db.ExpenseClaims
                .Where(c => c.DepartmentId == departmentId
                    && c.BudgetMonth == normalizedMonth
                    && (c.Status == ClaimStatus.PendingApproval
                        || c.Status == ClaimStatus.PendingPayment
                        || c.Status == ClaimStatus.Completed))
                .SumAsync(c => (decimal?)c.TotalAmount) ?? 0m;

            if (newAmount < usedAmount)
            {
                throw new BusinessException(
                    $"{department.Name} {normalizedMonth} 的预算额度不能低于当月已占用金额 ¥{usedAmount:F2}（已发生报销不可被预算下调挤占）");
            }

            if (budget == null)
            {
                db.DepartmentBudgets.Add(new DepartmentBudget
                {
                    DepartmentId = departmentId,
                    BudgetMonth = normalizedMonth,
                    BudgetAmount = newAmount,
                    CreatedAt = DateTime.Now
                });
            }
            else
            {
                budget.BudgetAmount = newAmount;
            }

            await db.SaveChangesAsync();
            await tx.CommitAsync();
        }
        catch (DbUpdateException ex) when (DbExceptionHelper.IsDuplicateKey(ex))
        {
            throw new BusinessException("该部门本月预算刚被其他管理员创建，请刷新后重试", 409);
        }
        catch (Exception ex) when (DbExceptionHelper.IsDeadlockOrLockTimeout(ex))
        {
            throw new BusinessException("预算正在被其他请求处理，本次修改未生效，请刷新后重试", 409);
        }

        var overview = await BuildOverviewAsync(normalizedMonth);
        return overview.Items.Single(i => i.DepartmentId == departmentId);
    }

    private async Task<BudgetOverviewDto> BuildOverviewAsync(string month)
    {
        var departments = await db.Departments.AsNoTracking()
            .OrderBy(d => d.Code)
            .Select(d => new { d.Id, d.Code, d.Name })
            .ToListAsync();

        var budgets = await db.DepartmentBudgets.AsNoTracking()
            .Where(b => b.BudgetMonth == month)
            .Select(b => new { b.Id, b.DepartmentId, b.BudgetAmount })
            .ToDictionaryAsync(b => b.DepartmentId);

        var usedRows = await db.ExpenseClaims.AsNoTracking()
            .Where(c => c.BudgetMonth == month
                && (c.Status == ClaimStatus.PendingApproval
                    || c.Status == ClaimStatus.PendingPayment
                    || c.Status == ClaimStatus.Completed))
            .GroupBy(c => c.DepartmentId)
            .Select(g => new
            {
                DepartmentId = g.Key,
                Amount = g.Sum(c => c.TotalAmount),
                Count = g.Count()
            })
            .ToListAsync();
        var usedMap = usedRows.ToDictionary(r => r.DepartmentId);

        // 历史月份仍未办结（审批中/待打款）的单据：仅展示为“历史在途占用”，不占本月预算额度。
        // 仅拉取在途单据的轻量列后按月比较，避免依赖不同 MySQL Provider 对字符串比较函数的翻译差异。
        var inFlight = await db.ExpenseClaims.AsNoTracking()
            .Where(c => c.BudgetMonth != null
                && (c.Status == ClaimStatus.PendingApproval || c.Status == ClaimStatus.PendingPayment))
            .Select(c => new { c.DepartmentId, c.BudgetMonth, c.TotalAmount })
            .ToListAsync();

        var carryMap = inFlight
            .Where(c => string.CompareOrdinal(c.BudgetMonth, month) < 0)
            .GroupBy(c => c.DepartmentId)
            .ToDictionary(
                g => g.Key,
                g => new { Amount = g.Sum(x => x.TotalAmount), Count = g.Count() });

        var items = new List<DepartmentBudgetItemDto>(departments.Count);
        foreach (var d in departments)
        {
            budgets.TryGetValue(d.Id, out var budget);
            usedMap.TryGetValue(d.Id, out var used);
            carryMap.TryGetValue(d.Id, out var carry);

            var budgetAmount = budget?.BudgetAmount ?? 0m;
            var usedAmount = used?.Amount ?? 0m;
            var remaining = budgetAmount - usedAmount;
            var rate = CalcUsageRate(budgetAmount, usedAmount);

            items.Add(new DepartmentBudgetItemDto(
                budget?.Id,
                d.Id,
                d.Code,
                d.Name,
                budgetAmount,
                usedAmount,
                remaining,
                rate,
                used?.Count ?? 0,
                carry?.Amount ?? 0m,
                carry?.Count ?? 0));
        }

        var totalBudget = items.Sum(i => i.BudgetAmount);
        var totalUsed = items.Sum(i => i.UsedAmount);
        var totalRemaining = items.Sum(i => i.RemainingAmount);
        var totalCarryover = items.Sum(i => i.CarryoverAmount);
        var totalCarryCount = items.Sum(i => i.CarryoverCount);

        return new BudgetOverviewDto(
            month,
            totalBudget,
            totalUsed,
            totalRemaining,
            CalcUsageRate(totalBudget, totalUsed),
            totalCarryover,
            totalCarryCount,
            items);
    }

    private static decimal CalcUsageRate(decimal budget, decimal used)
    {
        if (budget <= 0m) return used > 0m ? 100m : 0m;
        return Math.Round(used / budget * 100m, 1, MidpointRounding.AwayFromZero);
    }

    private static string NormalizeMonth(string? month)
    {
        var normalized = string.IsNullOrWhiteSpace(month)
            ? DateTime.Now.ToString("yyyy-MM")
            : month.Trim();

        if (!DateTime.TryParseExact(normalized, "yyyy-MM", CultureInfo.InvariantCulture, DateTimeStyles.None, out var parsed)
            || parsed.Year < 2000 || parsed.Year > 2099)
        {
            throw new BusinessException("月份格式不正确，应为 yyyy-MM（例如 2026-12）");
        }
        return normalized;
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
