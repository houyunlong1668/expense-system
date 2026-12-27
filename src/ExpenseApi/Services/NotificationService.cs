using ExpenseApi.Common;
using ExpenseApi.Data;
using ExpenseApi.DTOs;
using Microsoft.EntityFrameworkCore;

namespace ExpenseApi.Services;

public interface INotificationService
{
    Task<NotificationListDto> GetMyAsync(int userId);
    Task MarkReadAsync(int userId, int notificationId);
    Task MarkAllReadAsync(int userId);
}

public class NotificationService(AppDbContext db) : INotificationService
{
    public async Task<NotificationListDto> GetMyAsync(int userId)
    {
        var items = await db.Notifications
            .AsNoTracking()
            .Where(n => n.UserId == userId)
            .OrderByDescending(n => n.CreatedAt)
            .ThenByDescending(n => n.Id)
            .Take(50)
            .Select(n => new NotificationDto(n.Id, n.Title, n.Content, n.RelatedClaimId, n.IsRead, n.CreatedAt))
            .ToListAsync();

        var unreadCount = await db.Notifications
            .CountAsync(n => n.UserId == userId && !n.IsRead);

        return new NotificationListDto(items, unreadCount);
    }

    public async Task MarkReadAsync(int userId, int notificationId)
    {
        var entity = await db.Notifications.FirstOrDefaultAsync(n => n.Id == notificationId && n.UserId == userId)
            ?? throw new BusinessException("通知不存在", 404);

        if (!entity.IsRead)
        {
            entity.IsRead = true;
            await db.SaveChangesAsync();
        }
    }

    public async Task MarkAllReadAsync(int userId)
    {
        var unread = await db.Notifications.Where(n => n.UserId == userId && !n.IsRead).ToListAsync();
        if (unread.Count == 0) return;

        foreach (var n in unread) n.IsRead = true;
        await db.SaveChangesAsync();
    }
}
