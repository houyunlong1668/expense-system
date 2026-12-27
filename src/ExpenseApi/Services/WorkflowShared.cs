using ExpenseApi.Data;
using ExpenseApi.DTOs;
using ExpenseApi.Models;
using Microsoft.EntityFrameworkCore;

namespace ExpenseApi.Services;

/// <summary>单据查看权限与流程判断的统一口径，供详情、附件、审批等模块共用</summary>
public static class ClaimAccess
{
    public static bool CanView(User user, ExpenseClaim claim) =>
        claim.UserId == user.Id
        || user.Role == UserRole.Admin
        || (user.Role == UserRole.DeptManager && user.DepartmentId == claim.DepartmentId)
        || user.Role is UserRole.Finance or UserRole.Leader;

    public static bool IsOccupyingStatus(ClaimStatus status) =>
        status is ClaimStatus.PendingApproval or ClaimStatus.PendingPayment or ClaimStatus.Completed;
}

public static class ClaimSummaryMapping
{
    public static async Task<List<ClaimSummaryDto>> ToSummaryListAsync(
        IQueryable<ExpenseClaim> query, bool orderBySubmittedAt = false)
    {
        var ordered = orderBySubmittedAt
            ? query.OrderBy(c => c.SubmittedAt).ThenBy(c => c.Id)
            : query.OrderByDescending(c => c.CreatedAt).ThenByDescending(c => c.Id);

        var rows = await ordered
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

        return rows.Select(c => new ClaimSummaryDto(
            c.Id, c.ClaimNo, c.Title, c.TotalAmount, c.TotalTaxAmount,
            c.Status.ToString(), EnumLabels.StatusLabel(c.Status), c.CurrentStep, c.CurrentRound,
            c.ApplicantName, c.DepartmentName, c.CategoryName,
            c.ItemCount, c.CreatedAt, c.SubmittedAt)).ToList();
    }
}

public static class WorkflowNotify
{
    /// <summary>
    /// 查询某审批节点角色下所有“可审批该单据”的启用用户 ID：
    /// 部门主管限定同部门，所有角色均排除申请人本人（防自审）。
    /// </summary>
    public static async Task<List<int>> GetEligibleApproverIdsAsync(
        AppDbContext db, UserRole role, int claimDepartmentId, int applicantUserId)
    {
        var query = db.Users.AsNoTracking()
            .Where(u => u.IsActive && u.Role == role && u.Id != applicantUserId);
        if (role == UserRole.DeptManager)
            query = query.Where(u => u.DepartmentId == claimDepartmentId);

        return await query.Select(u => u.Id).ToListAsync();
    }

    /// <summary>向 DbContext 暂存通知实体（不单独 SaveChanges），由调用方随业务变更在同一事务内提交</summary>
    public static void AddNotifications(
        AppDbContext db, IEnumerable<int> userIds, string title, string content, int? relatedClaimId, DateTime now)
    {
        var distinctIds = userIds.Distinct().ToList();
        if (distinctIds.Count == 0) return;

        var safeTitle = title.Length > 100 ? title[..100] : title;
        var safeContent = content.Length > 500 ? content[..500] : content;

        foreach (var uid in distinctIds)
        {
            db.Notifications.Add(new Notification
            {
                UserId = uid,
                Title = safeTitle,
                Content = safeContent,
                RelatedClaimId = relatedClaimId,
                IsRead = false,
                CreatedAt = now
            });
        }
    }
}
