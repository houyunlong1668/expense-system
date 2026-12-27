using ExpenseApi.Common;
using ExpenseApi.Data;
using ExpenseApi.DTOs;
using ExpenseApi.Models;
using Microsoft.EntityFrameworkCore;

namespace ExpenseApi.Services;

public interface IAttachmentService
{
    Task<AttachmentInfoDto> UploadAsync(int userId, int claimId, IFormFile file, int version);
    Task<(string FullPath, string ContentType, string FileName)> GetDownloadInfoAsync(int userId, int attachmentId);
    Task DeleteAsync(int userId, int attachmentId, int version);
}

public class AttachmentService(AppDbContext db, IWebHostEnvironment env, IConfiguration config) : IAttachmentService
{
    private const int MaxAttachmentsPerClaim = 20;

    private static readonly Dictionary<string, string> AllowedExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        [".jpg"] = "image/jpeg",
        [".jpeg"] = "image/jpeg",
        [".png"] = "image/png",
        [".pdf"] = "application/pdf"
    };

    public async Task<AttachmentInfoDto> UploadAsync(int userId, int claimId, IFormFile file, int version)
    {
        var user = await GetActiveUserAsync(userId);
        if (user.Role == UserRole.Admin)
            throw new BusinessException("系统管理员角色不办理业务报销附件", 403);

        if (file == null || file.Length == 0)
            throw new BusinessException("上传文件不能为空");

        var maxMb = config.GetValue<int>("FileStorage:MaxFileSizeMb", 5);
        var maxBytes = maxMb * 1024L * 1024L;
        if (file.Length > maxBytes)
            throw new BusinessException($"附件大小不能超过 {maxMb}MB");

        var ext = Path.GetExtension(file.FileName)?.ToLowerInvariant() ?? string.Empty;
        if (!AllowedExtensions.TryGetValue(ext, out var mimeType))
            throw new BusinessException("仅支持上传 JPG、JPEG、PNG 图片或 PDF 文件");

        // 先加载到内存缓冲（已校验 <=5MB）做文件头魔数校验，防止改后缀伪装文件
        await using var ms = new MemoryStream();
        await file.CopyToAsync(ms);
        var bytes = ms.ToArray();
        if (!HasValidMagicBytes(bytes, ext))
            throw new BusinessException("文件内容与扩展名不符，请上传真实有效的图片或 PDF 文件");

        var now = DateTime.Now;
        string? fullPath = null;
        var committed = false;

        await using var tx = await db.Database.BeginTransactionAsync();
        try
        {
            // 先锁定单据主表行，再校验状态/版本/附件数量并递增 Version：
            // 并发上传同一旧 Version 时只有一个请求成功，其余在版本检查处返回 409，数量上限也不会被并发穿透
            var claim = await db.ExpenseClaims
                .FromSqlInterpolated($"SELECT * FROM ExpenseClaims WHERE Id = {claimId} FOR UPDATE")
                .FirstOrDefaultAsync()
                ?? throw new BusinessException("报销单不存在", 404);

            if (claim.UserId != userId)
                throw new BusinessException("只能为本人报销单上传附件", 403);
            if (!ClaimStatusSets.IsEditable(claim.Status))
                throw new BusinessException("单据进入审批后附件已冻结，仅草稿、已驳回、已撤回状态可上传附件");
            if (claim.Version != version)
                throw new BusinessException("单据已被修改，请刷新页面后再上传附件", 409);

            var existingCount = await db.Attachments.CountAsync(a => a.ClaimId == claimId);
            if (existingCount >= MaxAttachmentsPerClaim)
                throw new BusinessException($"单张报销单附件数量不能超过 {MaxAttachmentsPerClaim} 个");

            var uploadRoot = config["FileStorage:UploadRoot"] ?? "uploads";
            var rootAbs = Path.GetFullPath(Path.Combine(env.ContentRootPath, uploadRoot));
            var monthDir = now.ToString("yyyyMM");
            var fileNameOnDisk = $"{Guid.NewGuid():N}{ext}";
            var relPath = $"{monthDir}/{fileNameOnDisk}";
            var dirAbs = Path.Combine(rootAbs, monthDir);
            Directory.CreateDirectory(dirAbs);
            fullPath = Path.Combine(dirAbs, fileNameOnDisk);

            await System.IO.File.WriteAllBytesAsync(fullPath, bytes);

            var originalName = Path.GetFileName(file.FileName);
            if (originalName.Length > 255) originalName = originalName[..255];

            var attachment = new Attachment
            {
                ClaimId = claimId,
                OriginalFileName = originalName,
                FilePath = relPath,
                ContentType = mimeType,
                FileSize = file.Length,
                UploadedBy = userId,
                UploadedAt = now
            };
            db.Attachments.Add(attachment);

            // 附件属于单据内容，变更后递增持有行锁的主表 Version，使其他已打开的编辑页面感知并发修改
            claim.UpdatedAt = now;
            claim.Version++;

            await db.SaveChangesAsync();
            await tx.CommitAsync();
            committed = true;

            return new AttachmentInfoDto(attachment.Id, attachment.OriginalFileName, attachment.ContentType, attachment.FileSize, attachment.UploadedAt);
        }
        catch (DbUpdateConcurrencyException)
        {
            throw new BusinessException("单据刚被其他人修改，请刷新页面后再上传附件", 409);
        }
        catch (Exception ex) when (DbExceptionHelper.IsDeadlockOrLockTimeout(ex))
        {
            throw new BusinessException("单据正被其他操作处理，附件上传未生效，请刷新后重试", 409);
        }
        finally
        {
            // 未提交事务时清理刚写入但不会入库的孤儿文件
            if (!committed && fullPath != null)
            {
                try { System.IO.File.Delete(fullPath); } catch { /* 忽略清理异常 */ }
            }
        }
    }

    public async Task<(string FullPath, string ContentType, string FileName)> GetDownloadInfoAsync(int userId, int attachmentId)
    {
        var user = await GetActiveUserAsync(userId);

        var attachment = await db.Attachments
            .AsNoTracking()
            .Include(a => a.Claim)
            .FirstOrDefaultAsync(a => a.Id == attachmentId)
            ?? throw new BusinessException("附件记录不存在", 404);

        // 下载/预览权限与报销详情查看权限一致，防止通过遍历附件 ID 越权下载（IDOR）
        if (!ClaimAccess.CanView(user, attachment.Claim))
            throw new BusinessException("您没有权限查看该附件", 403);

        var uploadRoot = config["FileStorage:UploadRoot"] ?? "uploads";
        var rootAbs = Path.GetFullPath(Path.Combine(env.ContentRootPath, uploadRoot));
        var relative = attachment.FilePath.Replace('/', Path.DirectorySeparatorChar);
        var fullPath = Path.GetFullPath(Path.Combine(rootAbs, relative));

        if (!fullPath.StartsWith(rootAbs + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
            throw new BusinessException("附件路径不合法", 400);

        if (!System.IO.File.Exists(fullPath))
            throw new BusinessException("附件文件不存在或已被清理", 404);

        return (fullPath, attachment.ContentType, attachment.OriginalFileName);
    }

    public async Task DeleteAsync(int userId, int attachmentId, int version)
    {
        var user = await GetActiveUserAsync(userId);

        var claimId = await db.Attachments.AsNoTracking()
            .Where(a => a.Id == attachmentId)
            .Select(a => (int?)a.ClaimId)
            .FirstOrDefaultAsync()
            ?? throw new BusinessException("附件记录不存在", 404);

        string? fullPath = null;
        var committed = false;

        await using var tx = await db.Database.BeginTransactionAsync();
        try
        {
            // 与上传/编辑/提交保持相同加锁顺序：先锁单据主表行，再删除附件并递增 Version
            var claim = await db.ExpenseClaims
                .FromSqlInterpolated($"SELECT * FROM ExpenseClaims WHERE Id = {claimId} FOR UPDATE")
                .FirstOrDefaultAsync()
                ?? throw new BusinessException("报销单不存在", 404);

            var attachment = await db.Attachments
                .FirstOrDefaultAsync(a => a.Id == attachmentId && a.ClaimId == claimId)
                ?? throw new BusinessException("附件记录不存在", 404);

            if (claim.UserId != userId)
                throw new BusinessException("只能删除本人单据的附件", 403);
            if (user.Role == UserRole.Admin)
                throw new BusinessException("系统管理员不办理业务报销附件删除", 403);
            if (!ClaimStatusSets.IsEditable(claim.Status))
                throw new BusinessException("单据进入审批后附件已冻结，不可删除附件");
            if (claim.Version != version)
                throw new BusinessException("单据已被修改，请刷新页面后再操作附件", 409);

            var uploadRoot = config["FileStorage:UploadRoot"] ?? "uploads";
            var rootAbs = Path.GetFullPath(Path.Combine(env.ContentRootPath, uploadRoot));
            fullPath = Path.GetFullPath(Path.Combine(rootAbs, attachment.FilePath.Replace('/', Path.DirectorySeparatorChar)));

            db.Attachments.Remove(attachment);
            claim.UpdatedAt = DateTime.Now;
            claim.Version++;
            await db.SaveChangesAsync();
            await tx.CommitAsync();
            committed = true;
        }
        catch (DbUpdateConcurrencyException)
        {
            throw new BusinessException("单据刚被其他人修改，请刷新页面后再操作附件", 409);
        }
        catch (Exception ex) when (DbExceptionHelper.IsDeadlockOrLockTimeout(ex))
        {
            throw new BusinessException("单据正被其他操作处理，请刷新后重试", 409);
        }

        // 数据库提交后再删除磁盘文件（失败不影响数据一致性，仅产生可人工清理的孤儿文件）
        if (committed && fullPath != null)
        {
            var uploadRoot = config["FileStorage:UploadRoot"] ?? "uploads";
            var rootAbs = Path.GetFullPath(Path.Combine(env.ContentRootPath, uploadRoot));
            if (fullPath.StartsWith(rootAbs + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase) && System.IO.File.Exists(fullPath))
            {
                try { System.IO.File.Delete(fullPath); } catch { /* 忽略文件占用导致的删除失败 */ }
            }
        }
    }

    private static bool HasValidMagicBytes(byte[] data, string ext) => ext switch
    {
        ".pdf" => data.Length >= 4 && data[0] == 0x25 && data[1] == 0x50 && data[2] == 0x44 && data[3] == 0x46,
        ".png" => data.Length >= 4 && data[0] == 0x89 && data[1] == 0x50 && data[2] == 0x4E && data[3] == 0x47,
        ".jpg" or ".jpeg" => data.Length >= 3 && data[0] == 0xFF && data[1] == 0xD8 && data[2] == 0xFF,
        _ => false
    };

    private async Task<User> GetActiveUserAsync(int userId)
    {
        var user = await db.Users.AsNoTracking().FirstOrDefaultAsync(u => u.Id == userId)
            ?? throw new BusinessException("当前用户不存在", 401);
        if (!user.IsActive)
            throw new BusinessException("当前账号已被停用", 401);
        return user;
    }
}
