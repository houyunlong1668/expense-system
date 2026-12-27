using System.Security.Claims;
using ExpenseApi.Common;
using ExpenseApi.DTOs;
using ExpenseApi.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace ExpenseApi.Controllers;

[ApiController]
[Route("api/admin/rules")]
[Authorize]
public class AdminRulesController(IRuleAdminService ruleAdminService) : ControllerBase
{
    private int CurrentUserId => int.Parse(User.FindFirstValue(ClaimTypes.NameIdentifier)!);

    [HttpGet]
    public async Task<ActionResult<ApiResult<List<ApprovalRuleGroupDto>>>> List()
    {
        var list = await ruleAdminService.GetAllAsync(CurrentUserId);
        return Ok(ApiResult<List<ApprovalRuleGroupDto>>.Ok(list));
    }

    [HttpPost]
    public async Task<ActionResult<ApiResult<ApprovalRuleGroupDto>>> Create(SaveRuleGroupRequest request)
    {
        var result = await ruleAdminService.CreateAsync(CurrentUserId, request);
        return Ok(ApiResult<ApprovalRuleGroupDto>.Ok(result, "审批规则已创建"));
    }

    [HttpPut("{id:int}")]
    public async Task<ActionResult<ApiResult<ApprovalRuleGroupDto>>> Update(int id, SaveRuleGroupRequest request)
    {
        var result = await ruleAdminService.UpdateAsync(CurrentUserId, id, request);
        return Ok(ApiResult<ApprovalRuleGroupDto>.Ok(result, "审批规则已保存"));
    }

    [HttpDelete("{id:int}")]
    public async Task<ActionResult<ApiResult>> Delete(int id)
    {
        await ruleAdminService.DeleteAsync(CurrentUserId, id);
        return Ok(ApiResult.Ok("审批规则已删除"));
    }
}

[ApiController]
[Route("api/admin/users")]
[Authorize]
public class AdminUsersController(IUserAdminService userAdminService) : ControllerBase
{
    private int CurrentUserId => int.Parse(User.FindFirstValue(ClaimTypes.NameIdentifier)!);

    [HttpGet]
    public async Task<ActionResult<ApiResult<List<AdminUserDto>>>> List()
    {
        var list = await userAdminService.GetUsersAsync(CurrentUserId);
        return Ok(ApiResult<List<AdminUserDto>>.Ok(list));
    }

    [HttpPost]
    public async Task<ActionResult<ApiResult<AdminUserDto>>> Create(CreateUserRequest request)
    {
        var result = await userAdminService.CreateAsync(CurrentUserId, request);
        return Ok(ApiResult<AdminUserDto>.Ok(result, "用户创建成功"));
    }

    [HttpPut("{id:int}")]
    public async Task<ActionResult<ApiResult<AdminUserDto>>> Update(int id, UpdateUserRequest request)
    {
        var result = await userAdminService.UpdateAsync(CurrentUserId, id, request);
        return Ok(ApiResult<AdminUserDto>.Ok(result, "用户信息已保存"));
    }

    [HttpPost("{id:int}/reset-password")]
    public async Task<ActionResult<ApiResult>> ResetPassword(int id, ResetPasswordRequest request)
    {
        await userAdminService.ResetPasswordAsync(CurrentUserId, id, request);
        return Ok(ApiResult.Ok("密码已重置，下次登录请使用新密码"));
    }
}

[ApiController]
[Route("api/admin/categories")]
[Authorize]
public class AdminCategoriesController(ICategoryAdminService categoryAdminService) : ControllerBase
{
    private int CurrentUserId => int.Parse(User.FindFirstValue(ClaimTypes.NameIdentifier)!);

    [HttpGet]
    public async Task<ActionResult<ApiResult<List<AdminCategoryDto>>>> List()
    {
        var list = await categoryAdminService.GetAllAsync(CurrentUserId);
        return Ok(ApiResult<List<AdminCategoryDto>>.Ok(list));
    }

    [HttpPost]
    public async Task<ActionResult<ApiResult<AdminCategoryDto>>> Create(CreateCategoryRequest request)
    {
        var result = await categoryAdminService.CreateAsync(CurrentUserId, request);
        return Ok(ApiResult<AdminCategoryDto>.Ok(result, "费用科目已创建"));
    }

    [HttpPut("{id:int}")]
    public async Task<ActionResult<ApiResult<AdminCategoryDto>>> Update(int id, UpdateCategoryRequest request)
    {
        var result = await categoryAdminService.UpdateAsync(CurrentUserId, id, request);
        return Ok(ApiResult<AdminCategoryDto>.Ok(result, "费用科目已保存"));
    }
}
