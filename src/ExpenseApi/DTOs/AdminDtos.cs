using System.ComponentModel.DataAnnotations;
using ExpenseApi.Models;

namespace ExpenseApi.DTOs;

// ==================== 审批规则配置 ====================

public record RuleStepRequest(
    [param: Range(1, 20, ErrorMessage = "步骤序号必须在 1~20 之间")] int StepNo,
    [param: Required(ErrorMessage = "审批角色不能为空")] UserRole? ApproverRole
);

public record SaveRuleGroupRequest(
    [param: Required(ErrorMessage = "规则组名称不能为空")]
    [param: StringLength(100, MinimumLength = 1, ErrorMessage = "规则组名称长度需在 1~100 字之间")]
    string Name,
    [param: Range(typeof(decimal), "0", "9999999999.99", ErrorMessage = "最低金额必须在 0 ~ 9999999999.99 元之间")]
    decimal MinAmount,
    [param: Range(typeof(decimal), "0.01", "9999999999.99", ErrorMessage = "最高金额必须在 0.01 ~ 9999999999.99 元之间")]
    decimal? MaxAmount,
    [param: Range(1, 999, ErrorMessage = "优先级必须在 1~999 之间")]
    int Priority,
    bool IsEnabled,
    [param: Required(ErrorMessage = "至少配置 1 个审批步骤")]
    [param: MinLength(1, ErrorMessage = "至少配置 1 个审批步骤")]
    [param: MaxLength(8, ErrorMessage = "审批步骤最多 8 级")]
    List<RuleStepRequest> Steps
);

public record RuleStepDto(int StepNo, string ApproverRole, string ApproverRoleLabel);

public record ApprovalRuleGroupDto(
    int Id,
    string Name,
    decimal MinAmount,
    decimal? MaxAmount,
    int Priority,
    bool IsEnabled,
    List<RuleStepDto> Steps
);

// ==================== 用户管理 ====================

public record AdminUserDto(
    int Id,
    string Username,
    string RealName,
    string Role,
    string RoleLabel,
    int DepartmentId,
    string DepartmentName,
    bool IsActive,
    DateTime CreatedAt
);

public record CreateUserRequest(
    [param: Required(ErrorMessage = "登录账号不能为空")]
    [param: StringLength(50, MinimumLength = 2, ErrorMessage = "登录账号长度需在 2~50 位之间")]
    string Username,
    [param: Required(ErrorMessage = "姓名不能为空")]
    [param: StringLength(50, MinimumLength = 1, ErrorMessage = "姓名长度需在 1~50 字之间")]
    string RealName,
    [param: Required(ErrorMessage = "角色不能为空")]
    UserRole? Role,
    [param: Range(1, int.MaxValue, ErrorMessage = "所属部门无效")]
    int DepartmentId,
    [param: Required(ErrorMessage = "初始密码不能为空")]
    [param: StringLength(50, MinimumLength = 6, ErrorMessage = "初始密码长度需在 6~50 位之间")]
    string Password
);

public record UpdateUserRequest(
    [param: Required(ErrorMessage = "姓名不能为空")]
    [param: StringLength(50, MinimumLength = 1, ErrorMessage = "姓名长度需在 1~50 字之间")]
    string RealName,
    [param: Required(ErrorMessage = "角色不能为空")]
    UserRole? Role,
    [param: Range(1, int.MaxValue, ErrorMessage = "所属部门无效")]
    int DepartmentId,
    bool IsActive
);

public record ResetPasswordRequest(
    [param: Required(ErrorMessage = "新密码不能为空")]
    [param: StringLength(50, MinimumLength = 6, ErrorMessage = "新密码长度需在 6~50 位之间")]
    string NewPassword
);

// ==================== 费用科目字典 ====================

public record AdminCategoryDto(
    int Id,
    string Code,
    string Name,
    decimal DefaultTaxRate,
    bool IsEnabled,
    int SortOrder
);

public record CreateCategoryRequest(
    [param: Required(ErrorMessage = "科目编码不能为空")]
    [param: StringLength(20, MinimumLength = 2, ErrorMessage = "科目编码长度需在 2~20 位之间")]
    string Code,
    [param: Required(ErrorMessage = "科目名称不能为空")]
    [param: StringLength(50, MinimumLength = 1, ErrorMessage = "科目名称长度需在 1~50 字之间")]
    string Name,
    [param: Range(typeof(decimal), "0", "1", ErrorMessage = "默认税率必须在 0 ~ 1 之间（例如 13% 填 0.13）")]
    decimal DefaultTaxRate,
    [param: Range(0, 9999, ErrorMessage = "排序号必须在 0~9999 之间")]
    int SortOrder,
    bool IsEnabled
);

public record UpdateCategoryRequest(
    [param: Required(ErrorMessage = "科目名称不能为空")]
    [param: StringLength(50, MinimumLength = 1, ErrorMessage = "科目名称长度需在 1~50 字之间")]
    string Name,
    [param: Range(typeof(decimal), "0", "1", ErrorMessage = "默认税率必须在 0 ~ 1 之间（例如 13% 填 0.13）")]
    decimal DefaultTaxRate,
    [param: Range(0, 9999, ErrorMessage = "排序号必须在 0~9999 之间")]
    int SortOrder,
    bool IsEnabled
);
