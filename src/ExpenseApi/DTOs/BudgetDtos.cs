using System.ComponentModel.DataAnnotations;

namespace ExpenseApi.DTOs;

/// <summary>设置/调整某部门某月预算额度的请求（不存在则新建，存在则更新）</summary>
public record UpdateBudgetRequest(
    [param: Range(typeof(decimal), "0", "999999999999.99", ErrorMessage = "预算金额必须在 0 ~ 999999999999.99 元之间")]
    decimal BudgetAmount
);

/// <summary>单个部门在指定月份的预算执行情况</summary>
public record DepartmentBudgetItemDto(
    int? BudgetId,
    int DepartmentId,
    string DepartmentCode,
    string DepartmentName,
    decimal BudgetAmount,
    decimal UsedAmount,
    decimal RemainingAmount,
    decimal UsageRate,
    int ClaimCount,
    decimal CarryoverAmount,
    int CarryoverCount
);

/// <summary>指定月份全公司部门预算执行总览</summary>
public record BudgetOverviewDto(
    string Month,
    decimal TotalBudget,
    decimal TotalUsed,
    decimal TotalRemaining,
    decimal TotalUsageRate,
    decimal TotalCarryoverAmount,
    int TotalCarryoverCount,
    List<DepartmentBudgetItemDto> Items
);
