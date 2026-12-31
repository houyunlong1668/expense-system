using System.Text.RegularExpressions;
using ExpenseApi.Common;
using ExpenseApi.Data;
using ExpenseApi.DTOs;
using ExpenseApi.Models;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace ExpenseApi.Services;

internal static class AdminGuard
{
    public static async Task<User> RequireAdminAsync(AppDbContext db, int userId)
    {
        var user = await db.Users.AsNoTracking().FirstOrDefaultAsync(u => u.Id == userId)
            ?? throw new BusinessException("当前用户不存在", 401);
        if (!user.IsActive)
            throw new BusinessException("当前账号已被停用", 401);
        if (user.Role != UserRole.Admin)
            throw new BusinessException("仅系统管理员可访问管理后台", 403);
        return user;
    }
}

// ==================== 审批规则配置 ====================

public interface IRuleAdminService
{
    Task<List<ApprovalRuleGroupDto>> GetAllAsync(int userId);
    Task<ApprovalRuleGroupDto> CreateAsync(int userId, SaveRuleGroupRequest request);
    Task<ApprovalRuleGroupDto> UpdateAsync(int userId, int id, SaveRuleGroupRequest request);
    Task DeleteAsync(int userId, int id);
}

/// <summary>
/// 审批规则模板维护：仅 Admin；模板修改/删除不影响已提交单据（历史单据使用 ClaimApprovalSteps 快照）。
/// 启用规则之间金额区间不得重叠（左闭右开），审批角色仅允许 DeptManager/Finance/Leader。
/// </summary>
public class RuleAdminService(AppDbContext db) : IRuleAdminService
{
    public async Task<List<ApprovalRuleGroupDto>> GetAllAsync(int userId)
    {
        await AdminGuard.RequireAdminAsync(db, userId);
        var groups = await db.ApprovalRuleGroups.AsNoTracking()
            .Include(g => g.Steps)
            .OrderBy(g => g.Priority)
            .ThenBy(g => g.MinAmount)
            .ThenBy(g => g.Id)
            .ToListAsync();
        return groups.Select(MapEntity).ToList();
    }

    public async Task<ApprovalRuleGroupDto> CreateAsync(int userId, SaveRuleGroupRequest request)
    {
        await AdminGuard.RequireAdminAsync(db, userId);
        var data = ValidateRequest(request);

        await using var tx = await db.Database.BeginTransactionAsync();
        try
        {
            // 锁定全部规则组，串行化管理员并发维护，避免两个启用规则同时通过“不重叠”校验
            var locked = await db.ApprovalRuleGroups
                .FromSqlRaw("SELECT * FROM ApprovalRuleGroups FOR UPDATE")
                .ToListAsync();

            if (data.IsEnabled)
                EnsureNoOverlap(locked, null, data.MinAmount, data.MaxAmount);

            var group = new ApprovalRuleGroup
            {
                Name = data.Name,
                MinAmount = data.MinAmount,
                MaxAmount = data.MaxAmount,
                Priority = data.Priority,
                IsEnabled = data.IsEnabled
            };
            for (var i = 0; i < data.Roles.Count; i++)
            {
                group.Steps.Add(new ApprovalRuleStep { StepNo = i + 1, ApproverRole = data.Roles[i] });
            }

            db.ApprovalRuleGroups.Add(group);
            await db.SaveChangesAsync();
            await tx.CommitAsync();

            return BuildDto(group.Id, data);
        }
        catch (Exception ex) when (DbExceptionHelper.IsDeadlockOrLockTimeout(ex))
        {
            throw new BusinessException("审批规则正在被其他管理员维护，本次保存未生效，请刷新后重试", 409);
        }
    }

    public async Task<ApprovalRuleGroupDto> UpdateAsync(int userId, int id, SaveRuleGroupRequest request)
    {
        await AdminGuard.RequireAdminAsync(db, userId);
        var data = ValidateRequest(request);

        await using var tx = await db.Database.BeginTransactionAsync();
        try
        {
            var locked = await db.ApprovalRuleGroups
                .FromSqlRaw("SELECT * FROM ApprovalRuleGroups FOR UPDATE")
                .ToListAsync();
            var group = locked.FirstOrDefault(g => g.Id == id)
                ?? throw new BusinessException("审批规则组不存在", 404);
            await db.Entry(group).Collection(g => g.Steps).LoadAsync();

            if (data.IsEnabled)
                EnsureNoOverlap(locked, id, data.MinAmount, data.MaxAmount);

            group.Name = data.Name;
            group.MinAmount = data.MinAmount;
            group.MaxAmount = data.MaxAmount;
            group.Priority = data.Priority;
            group.IsEnabled = data.IsEnabled;

            // 先删除旧步骤并落库，避免同 (RuleGroupId, StepNo) 唯一索引在“删旧插新”同批提交时冲突
            db.ApprovalRuleSteps.RemoveRange(group.Steps);
            await db.SaveChangesAsync();

            for (var i = 0; i < data.Roles.Count; i++)
            {
                db.ApprovalRuleSteps.Add(new ApprovalRuleStep
                {
                    RuleGroupId = group.Id,
                    StepNo = i + 1,
                    ApproverRole = data.Roles[i]
                });
            }
            await db.SaveChangesAsync();
            await tx.CommitAsync();

            return BuildDto(group.Id, data);
        }
        catch (Exception ex) when (DbExceptionHelper.IsDeadlockOrLockTimeout(ex))
        {
            throw new BusinessException("审批规则正在被其他管理员维护，本次保存未生效，请刷新后重试", 409);
        }
    }

    public async Task DeleteAsync(int userId, int id)
    {
        await AdminGuard.RequireAdminAsync(db, userId);

        await using var tx = await db.Database.BeginTransactionAsync();
        try
        {
            var locked = await db.ApprovalRuleGroups
                .FromSqlRaw("SELECT * FROM ApprovalRuleGroups FOR UPDATE")
                .ToListAsync();
            var group = locked.FirstOrDefault(g => g.Id == id)
                ?? throw new BusinessException("审批规则组不存在", 404);

            db.ApprovalRuleGroups.Remove(group);
            await db.SaveChangesAsync();
            await tx.CommitAsync();
        }
        catch (Exception ex) when (DbExceptionHelper.IsDeadlockOrLockTimeout(ex))
        {
            throw new BusinessException("审批规则正在被其他管理员维护，本次删除未生效，请刷新后重试", 409);
        }
    }

    private static RuleData ValidateRequest(SaveRuleGroupRequest request)
    {
        var name = (request.Name ?? string.Empty).Trim();
        if (name.Length == 0) throw new BusinessException("规则组名称不能为空");
        if (name.Length > 100) throw new BusinessException("规则组名称不能超过 100 字");

        var min = decimal.Round(request.MinAmount, 2, MidpointRounding.AwayFromZero);
        decimal? max = request.MaxAmount.HasValue
            ? decimal.Round(request.MaxAmount.Value, 2, MidpointRounding.AwayFromZero)
            : null;
        if (max.HasValue && max.Value <= min)
            throw new BusinessException("最高金额必须大于最低金额（金额区间为左闭右开 [最低, 最高)）");

        if (request.Steps == null || request.Steps.Count == 0)
            throw new BusinessException("审批规则至少需要配置 1 个审批步骤");
        if (request.Steps.Count > 8)
            throw new BusinessException("审批步骤最多配置 8 级");
        if (request.Steps.Select(s => s.StepNo).Distinct().Count() != request.Steps.Count)
            throw new BusinessException("审批步骤序号不能重复");

        var ordered = request.Steps.OrderBy(s => s.StepNo).ToList();
        var roles = new List<UserRole>(ordered.Count);
        foreach (var step in ordered)
        {
            if (!step.ApproverRole.HasValue)
                throw new BusinessException("审批角色不能为空");
            var role = step.ApproverRole.Value;
            if (!Enum.IsDefined(typeof(UserRole), role) || !ClaimStatusSets.ApproverRoles.Contains(role))
                throw new BusinessException("审批角色仅允许配置：部门主管、财务、分管领导（不能配置员工或系统管理员）");
            roles.Add(role);
        }

        return new RuleData(name, min, max, request.Priority, request.IsEnabled, roles);
    }

    private static void EnsureNoOverlap(
        IEnumerable<ApprovalRuleGroup> existing, int? excludeId, decimal min, decimal? max)
    {
        foreach (var other in existing)
        {
            if (other.Id == excludeId || !other.IsEnabled) continue;
            if (min < (other.MaxAmount ?? decimal.MaxValue) && other.MinAmount < (max ?? decimal.MaxValue))
            {
                var otherRange = other.MaxAmount.HasValue
                    ? $"[{other.MinAmount:F2}, {other.MaxAmount.Value:F2})"
                    : $"[{other.MinAmount:F2}, +∞)";
                throw new BusinessException(
                    $"启用规则的金额区间不能重叠：与已有规则「{other.Name}」区间 {otherRange} 冲突，请调整金额区间或先停用其中一条");
            }
        }
    }

    private static ApprovalRuleGroupDto BuildDto(int id, RuleData data) => new(
        id, data.Name, data.MinAmount, data.MaxAmount, data.Priority, data.IsEnabled,
        data.Roles.Select((r, idx) => new RuleStepDto(idx + 1, r.ToString(), EnumLabels.RoleLabel(r))).ToList());

    private static ApprovalRuleGroupDto MapEntity(ApprovalRuleGroup g) => new(
        g.Id, g.Name, g.MinAmount, g.MaxAmount, g.Priority, g.IsEnabled,
        g.Steps.OrderBy(s => s.StepNo)
            .Select(s => new RuleStepDto(s.StepNo, s.ApproverRole.ToString(), EnumLabels.RoleLabel(s.ApproverRole)))
            .ToList());

    private sealed record RuleData(string Name, decimal MinAmount, decimal? MaxAmount, int Priority, bool IsEnabled, List<UserRole> Roles);
}

// ==================== 用户管理 ====================

public interface IUserAdminService
{
    Task<List<AdminUserDto>> GetUsersAsync(int userId);
    Task<AdminUserDto> CreateAsync(int userId, CreateUserRequest request);
    Task<AdminUserDto> UpdateAsync(int userId, int id, UpdateUserRequest request);
    Task ResetPasswordAsync(int userId, int id, ResetPasswordRequest request);
}

/// <summary>
/// 用户管理：仅 Admin；支持新增、编辑角色/部门/启用状态与重置密码。
/// 保护当前登录管理员自身不被停用/降权/调岗，并保证系统至少保留一名启用的系统管理员。
/// 角色、部门、启用状态变化会在下一次请求被 JWT 实时校验立即拦截（旧 Token 失效）。
/// </summary>
public class UserAdminService(AppDbContext db) : IUserAdminService
{
    private static readonly Regex UsernameRegex = new("^[A-Za-z0-9_]+$", RegexOptions.Compiled);

    public async Task<List<AdminUserDto>> GetUsersAsync(int userId)
    {
        await AdminGuard.RequireAdminAsync(db, userId);
        var users = await db.Users.AsNoTracking()
            .Include(u => u.Department)
            .OrderBy(u => u.Id)
            .ToListAsync();
        return users.Select(Map).ToList();
    }

    public async Task<AdminUserDto> CreateAsync(int userId, CreateUserRequest request)
    {
        await AdminGuard.RequireAdminAsync(db, userId);

        var username = (request.Username ?? string.Empty).Trim();
        var realName = (request.RealName ?? string.Empty).Trim();
        ValidateUsername(username);
        ValidateRealName(realName);
        var role = ValidateRole(request.Role);
        var department = await ValidateDepartmentAsync(request.DepartmentId);
        ValidatePassword(request.Password, "初始密码");

        if (await db.Users.AnyAsync(u => u.Username == username))
            throw new BusinessException("登录账号已存在，请更换账号名", 409);

        var user = new User
        {
            Username = username,
            RealName = realName,
            Role = role,
            DepartmentId = department.Id,
            IsActive = true,
            CreatedAt = DateTime.Now
        };
        user.PasswordHash = new PasswordHasher<User>().HashPassword(user, request.Password);

        db.Users.Add(user);
        try
        {
            await db.SaveChangesAsync();
        }
        catch (DbUpdateException ex) when (DbExceptionHelper.IsDuplicateKey(ex))
        {
            throw new BusinessException("登录账号已存在，请更换账号名", 409);
        }
        catch (Exception ex) when (DbExceptionHelper.IsDeadlockOrLockTimeout(ex))
        {
            throw new BusinessException("用户数据正在被其他请求处理，请刷新后重试", 409);
        }

        return new AdminUserDto(
            user.Id, user.Username, user.RealName, user.Role.ToString(), EnumLabels.RoleLabel(user.Role),
            department.Id, department.Name, user.IsActive, user.CreatedAt);
    }

    public async Task<AdminUserDto> UpdateAsync(int userId, int id, UpdateUserRequest request)
    {
        var currentAdmin = await AdminGuard.RequireAdminAsync(db, userId);

        var realName = (request.RealName ?? string.Empty).Trim();
        ValidateRealName(realName);
        var role = ValidateRole(request.Role);
        var department = await ValidateDepartmentAsync(request.DepartmentId);

        await using var tx = await db.Database.BeginTransactionAsync();
        try
        {
            // 固定先锁全部管理员账号（按 Id 排序），再锁目标用户，串行化涉及管理员角色的并发修改
            var admins = await db.Users
                .FromSqlRaw("SELECT * FROM Users WHERE Role = 'Admin' ORDER BY Id FOR UPDATE")
                .ToListAsync();
            var target = admins.FirstOrDefault(u => u.Id == id)
                ?? await db.Users.FromSqlInterpolated($"SELECT * FROM Users WHERE Id = {id} FOR UPDATE").FirstOrDefaultAsync()
                ?? throw new BusinessException("用户不存在", 404);

            if (target.Id == currentAdmin.Id)
            {
                if (role != UserRole.Admin || !request.IsActive || department.Id != target.DepartmentId)
                    throw new BusinessException("不能修改当前登录管理员自己的角色、所属部门或启用状态");
            }

            if (target.Role == UserRole.Admin && target.IsActive && (role != UserRole.Admin || !request.IsActive))
            {
                var remainingActiveAdmins = admins.Count(a => a.Id != target.Id && a.IsActive);
                if (remainingActiveAdmins == 0)
                    throw new BusinessException("系统至少需要保留一名启用的系统管理员，不能停用或降权最后一名管理员");
            }

            target.RealName = realName;
            target.Role = role;
            target.DepartmentId = department.Id;
            target.IsActive = request.IsActive;

            await db.SaveChangesAsync();
            await tx.CommitAsync();

            return new AdminUserDto(
                target.Id, target.Username, target.RealName, target.Role.ToString(), EnumLabels.RoleLabel(target.Role),
                department.Id, department.Name, target.IsActive, target.CreatedAt);
        }
        catch (Exception ex) when (DbExceptionHelper.IsDeadlockOrLockTimeout(ex))
        {
            throw new BusinessException("用户数据正在被其他请求处理，本次修改未生效，请刷新后重试", 409);
        }
    }

    public async Task ResetPasswordAsync(int userId, int id, ResetPasswordRequest request)
    {
        await AdminGuard.RequireAdminAsync(db, userId);
        ValidatePassword(request.NewPassword, "新密码");

        var user = await db.Users.FirstOrDefaultAsync(u => u.Id == id)
            ?? throw new BusinessException("用户不存在", 404);
        user.PasswordHash = new PasswordHasher<User>().HashPassword(user, request.NewPassword);
        // 令牌版本自增：重置密码后旧密码不能登录，已签发的旧 JWT 也在下一次请求被实时校验拒绝
        user.TokenVersion++;

        try
        {
            await db.SaveChangesAsync();
        }
        catch (Exception ex) when (DbExceptionHelper.IsDeadlockOrLockTimeout(ex))
        {
            throw new BusinessException("用户数据正在被其他请求处理，请刷新后重试", 409);
        }
    }

    private async Task<Department> ValidateDepartmentAsync(int departmentId)
    {
        var department = await db.Departments.AsNoTracking().FirstOrDefaultAsync(d => d.Id == departmentId)
            ?? throw new BusinessException("所选部门不存在");
        return department;
    }

    private static UserRole ValidateRole(UserRole? value)
    {
        if (!value.HasValue) throw new BusinessException("角色不能为空");
        if (!Enum.IsDefined(typeof(UserRole), value.Value))
            throw new BusinessException("角色不合法");
        return value.Value;
    }

    private static void ValidateUsername(string username)
    {
        if (username.Length is < 2 or > 50)
            throw new BusinessException("登录账号长度需在 2~50 位之间");
        if (!UsernameRegex.IsMatch(username))
            throw new BusinessException("登录账号只能包含字母、数字和下划线");
    }

    private static void ValidateRealName(string realName)
    {
        if (realName.Length is < 1 or > 50)
            throw new BusinessException("姓名长度需在 1~50 字之间");
    }

    private static void ValidatePassword(string? password, string label)
    {
        if (string.IsNullOrWhiteSpace(password) || password.Length is < 6 or > 50)
            throw new BusinessException($"{label}长度需在 6~50 位之间");
    }

    private static AdminUserDto Map(User u) => new(
        u.Id, u.Username, u.RealName, u.Role.ToString(), EnumLabels.RoleLabel(u.Role),
        u.DepartmentId, u.Department.Name, u.IsActive, u.CreatedAt);
}

// ==================== 费用科目字典 ====================

public interface ICategoryAdminService
{
    Task<List<AdminCategoryDto>> GetAllAsync(int userId);
    Task<AdminCategoryDto> CreateAsync(int userId, CreateCategoryRequest request);
    Task<AdminCategoryDto> UpdateAsync(int userId, int id, UpdateCategoryRequest request);
}

/// <summary>
/// 费用科目字典维护：仅 Admin；编码创建后不可修改；停用后新建报销不可选，历史单据仍可正常查看。
/// </summary>
public class CategoryAdminService(AppDbContext db) : ICategoryAdminService
{
    private static readonly Regex CodeRegex = new("^[A-Z0-9_]+$", RegexOptions.Compiled);

    public async Task<List<AdminCategoryDto>> GetAllAsync(int userId)
    {
        await AdminGuard.RequireAdminAsync(db, userId);
        var list = await db.ExpenseCategories.AsNoTracking()
            .OrderBy(c => c.SortOrder).ThenBy(c => c.Id)
            .ToListAsync();
        return list.Select(Map).ToList();
    }

    public async Task<AdminCategoryDto> CreateAsync(int userId, CreateCategoryRequest request)
    {
        await AdminGuard.RequireAdminAsync(db, userId);

        var code = (request.Code ?? string.Empty).Trim().ToUpperInvariant();
        var name = (request.Name ?? string.Empty).Trim();
        ValidateCode(code);
        ValidateName(name);
        ValidateTaxRate(request.DefaultTaxRate);
        ValidateSortOrder(request.SortOrder);

        if (await db.ExpenseCategories.AnyAsync(c => c.Code == code))
            throw new BusinessException($"科目编码 {code} 已存在", 409);

        var category = new ExpenseCategory
        {
            Code = code,
            Name = name,
            DefaultTaxRate = decimal.Round(request.DefaultTaxRate, 4, MidpointRounding.AwayFromZero),
            IsEnabled = request.IsEnabled,
            SortOrder = request.SortOrder
        };
        db.ExpenseCategories.Add(category);
        try
        {
            await db.SaveChangesAsync();
        }
        catch (DbUpdateException ex) when (DbExceptionHelper.IsDuplicateKey(ex))
        {
            throw new BusinessException($"科目编码 {code} 已存在", 409);
        }
        catch (Exception ex) when (DbExceptionHelper.IsDeadlockOrLockTimeout(ex))
        {
            throw new BusinessException("科目字典正在被其他请求处理，请刷新后重试", 409);
        }

        return Map(category);
    }

    public async Task<AdminCategoryDto> UpdateAsync(int userId, int id, UpdateCategoryRequest request)
    {
        await AdminGuard.RequireAdminAsync(db, userId);

        var name = (request.Name ?? string.Empty).Trim();
        ValidateName(name);
        ValidateTaxRate(request.DefaultTaxRate);
        ValidateSortOrder(request.SortOrder);

        await using var tx = await db.Database.BeginTransactionAsync();
        try
        {
            var category = await db.ExpenseCategories
                .FromSqlInterpolated($"SELECT * FROM ExpenseCategories WHERE Id = {id} FOR UPDATE")
                .FirstOrDefaultAsync()
                ?? throw new BusinessException("费用科目不存在", 404);

            category.Name = name;
            category.DefaultTaxRate = decimal.Round(request.DefaultTaxRate, 4, MidpointRounding.AwayFromZero);
            category.SortOrder = request.SortOrder;
            category.IsEnabled = request.IsEnabled;

            await db.SaveChangesAsync();
            await tx.CommitAsync();
            return Map(category);
        }
        catch (Exception ex) when (DbExceptionHelper.IsDeadlockOrLockTimeout(ex))
        {
            throw new BusinessException("科目字典正在被其他请求处理，本次修改未生效，请刷新后重试", 409);
        }
    }

    private static void ValidateCode(string code)
    {
        if (code.Length is < 2 or > 20)
            throw new BusinessException("科目编码长度需在 2~20 位之间");
        if (!CodeRegex.IsMatch(code))
            throw new BusinessException("科目编码只能包含大写字母、数字和下划线");
    }

    private static void ValidateName(string name)
    {
        if (name.Length is < 1 or > 50)
            throw new BusinessException("科目名称长度需在 1~50 字之间");
    }

    private static void ValidateTaxRate(decimal rate)
    {
        if (rate < 0m || rate > 1m)
            throw new BusinessException("默认税率必须在 0 ~ 1 之间（例如 13% 填 0.13）");
    }

    private static void ValidateSortOrder(int sortOrder)
    {
        if (sortOrder is < 0 or > 9999)
            throw new BusinessException("排序号必须在 0~9999 之间");
    }

    private static AdminCategoryDto Map(ExpenseCategory c) => new(
        c.Id, c.Code, c.Name, c.DefaultTaxRate, c.IsEnabled, c.SortOrder);
}
