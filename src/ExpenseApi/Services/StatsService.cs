using ExpenseApi.Common;
using ExpenseApi.Data;
using ExpenseApi.DTOs;
using ExpenseApi.Models;
using Microsoft.EntityFrameworkCore;

namespace ExpenseApi.Services;

public interface IStatsService
{
    Task<StatsOverviewDto> GetOverviewAsync(int userId, int months);
}

/// <summary>
/// 统计报表：统一以“已完成（财务已确认打款）”单据为口径，科目占比按报销明细行聚合。
/// 时间维度按 CompletedAt（确认打款归档时间）所在自然月归属。
/// </summary>
public class StatsService(AppDbContext db) : IStatsService
{
    public async Task<StatsOverviewDto> GetOverviewAsync(int userId, int months)
    {
        var user = await db.Users.AsNoTracking().FirstOrDefaultAsync(u => u.Id == userId)
            ?? throw new BusinessException("当前用户不存在", 401);
        if (!user.IsActive)
            throw new BusinessException("当前账号已被停用", 401);
        if (user.Role is not (UserRole.Finance or UserRole.Leader or UserRole.Admin))
            throw new BusinessException("仅财务、分管领导和管理员可查看统计报表", 403);
        if (months is < 1 or > 24)
            throw new BusinessException("统计月份范围必须在 1~24 个月之间");

        var now = DateTime.Now;
        var currentMonth = new DateTime(now.Year, now.Month, 1);
        var startMonth = currentMonth.AddMonths(-(months - 1));
        var endExclusive = currentMonth.AddMonths(1);

        var claims = await db.ExpenseClaims.AsNoTracking()
            .Where(c => c.Status == ClaimStatus.Completed
                && c.CompletedAt != null
                && c.CompletedAt >= startMonth
                && c.CompletedAt < endExclusive)
            .Select(c => new
            {
                c.Id,
                c.DepartmentId,
                DepartmentName = c.Department.Name,
                c.TotalAmount,
                c.TotalTaxAmount,
                CompletedAt = c.CompletedAt!.Value
            })
            .ToListAsync();

        var totalAmount = claims.Sum(c => c.TotalAmount);
        var totalTax = claims.Sum(c => c.TotalTaxAmount);
        var totalCount = claims.Count;

        // 1. 连续月份趋势（没有单据的月份补 0，保证折线连续）
        var trendMap = Enumerable.Range(0, months)
            .ToDictionary(
                i => startMonth.AddMonths(i).ToString("yyyy-MM"),
                _ => new { Amount = 0m, Tax = 0m, Count = 0 });

        foreach (var g in claims.GroupBy(c => c.CompletedAt.ToString("yyyy-MM")))
        {
            if (trendMap.ContainsKey(g.Key))
            {
                trendMap[g.Key] = new
                {
                    Amount = g.Sum(x => x.TotalAmount),
                    Tax = g.Sum(x => x.TotalTaxAmount),
                    Count = g.Count()
                };
            }
        }

        var trend = trendMap
            .OrderBy(kv => kv.Key)
            .Select(kv => new MonthlyTrendPointDto(kv.Key, kv.Value.Amount, kv.Value.Tax, kv.Value.Count))
            .ToList();

        // 2. 部门报销排行（金额降序，金额相同按部门名升序）
        var ranking = claims
            .GroupBy(c => new { c.DepartmentId, c.DepartmentName })
            .Select(g => new DepartmentRankItemDto(
                g.Key.DepartmentId,
                g.Key.DepartmentName,
                g.Sum(x => x.TotalAmount),
                g.Count()))
            .Where(x => x.Amount > 0)
            .OrderByDescending(x => x.Amount)
            .ThenBy(x => x.DepartmentName)
            .ToList();

        // 3. 费用科目占比：按 ExpenseItems 明细行聚合，而不是只看单据主科目
        var categoryShare = new List<CategoryShareItemDto>();
        if (claims.Count > 0)
        {
            var claimIds = claims.Select(c => c.Id).ToList();
            var itemRows = await db.ExpenseItems.AsNoTracking()
                .Where(i => claimIds.Contains(i.ClaimId))
                .GroupBy(i => new { i.CategoryId, i.Category.Name })
                .Select(g => new
                {
                    g.Key.CategoryId,
                    CategoryName = g.Key.Name,
                    Amount = g.Sum(x => x.Amount)
                })
                .ToListAsync();

            categoryShare = itemRows
                .Where(x => x.Amount > 0)
                .OrderByDescending(x => x.Amount)
                .ThenBy(x => x.CategoryName)
                .Select(x => new CategoryShareItemDto(
                    x.CategoryId,
                    x.CategoryName,
                    x.Amount,
                    totalAmount > 0 ? Math.Round(x.Amount / totalAmount * 100m, 1, MidpointRounding.AwayFromZero) : 0m))
                .ToList();
        }

        return new StatsOverviewDto(
            months,
            startMonth.ToString("yyyy-MM"),
            currentMonth.ToString("yyyy-MM"),
            totalAmount,
            totalTax,
            totalCount,
            totalCount > 0 ? Math.Round(totalAmount / totalCount, 2, MidpointRounding.AwayFromZero) : 0m,
            trend,
            ranking,
            categoryShare);
    }
}
