namespace ExpenseApi.Models;

/// <summary>系统角色（RBAC 中的角色维度）</summary>
public enum UserRole
{
    Employee = 0,    // 员工
    DeptManager = 1, // 部门主管
    Finance = 2,     // 财务
    Leader = 3,      // 分管领导（大额终审）
    Admin = 4        // 系统管理员
}

/// <summary>报销单状态机（撤回与作废严格分离，详见 docs/业务流程规则定稿.md）</summary>
public enum ClaimStatus
{
    Draft = 0,            // 草稿（可编辑、可物理删除、可提交）
    PendingApproval = 1,  // 审批中（具体级别看 CurrentStep，占用预算与发票号）
    PendingPayment = 2,   // 审批全部通过，待财务复核与打款（不可撤回，占用预算与发票号）
    Completed = 3,        // 已完成（已打款归档，终态）
    Rejected = 4,         // 已驳回（可修改后按新轮次重提，或作废；不占用预算与发票号）
    Withdrawn = 5,        // 已撤回（申请人主动撤回，可修改后按新轮次重提，或作废；不占用预算与发票号）
    Cancelled = 6,        // 已作废（终态，不可重提、不可物理删除；不占用预算与发票号）
    AuditRejected = 7     // 已稽核驳回（打款归档后事后稽核认定造假，终态；释放预算但继续占用发票号防止重复报销）
}

/// <summary>单据审批节点快照的状态</summary>
public enum ApprovalNodeStatus
{
    Pending = 0,  // 待审批
    Approved = 1, // 已通过
    Rejected = 2, // 已驳回
    Skipped = 3   // 未审结（因本单被驳回或撤回而提前终止流转）
}

public enum ApprovalActionType
{
    Approved = 0, // 通过
    Rejected = 1  // 驳回
}

public static class EnumLabels
{
    public static string RoleLabel(UserRole role) => role switch
    {
        UserRole.Employee => "员工",
        UserRole.DeptManager => "部门主管",
        UserRole.Finance => "财务",
        UserRole.Leader => "分管领导",
        UserRole.Admin => "系统管理员",
        _ => role.ToString()
    };

    public static string StatusLabel(ClaimStatus status) => status switch
    {
        ClaimStatus.Draft => "草稿",
        ClaimStatus.PendingApproval => "审批中",
        ClaimStatus.PendingPayment => "待打款",
        ClaimStatus.Completed => "已完成",
        ClaimStatus.Rejected => "已驳回",
        ClaimStatus.Withdrawn => "已撤回",
        ClaimStatus.Cancelled => "已作废",
        ClaimStatus.AuditRejected => "已稽核驳回",
        _ => status.ToString()
    };

    public static string NodeStatusLabel(ApprovalNodeStatus status) => status switch
    {
        ApprovalNodeStatus.Pending => "待审批",
        ApprovalNodeStatus.Approved => "已通过",
        ApprovalNodeStatus.Rejected => "已驳回",
        ApprovalNodeStatus.Skipped => "未审结",
        _ => status.ToString()
    };

    public static string ActionLabel(ApprovalActionType action) => action switch
    {
        ApprovalActionType.Approved => "同意",
        ApprovalActionType.Rejected => "驳回",
        _ => action.ToString()
    };
}

/// <summary>业务口径统一的状态集合（内存判断用；EF 数据库查询请用显式 == / || 条件以保证 SQL 翻译）</summary>
public static class ClaimStatusSets
{
    /// <summary>占用部门预算的状态（同时占用发票号）：提交生效后占用，驳回/撤回/作废/草稿均不占用</summary>
    public static readonly ClaimStatus[] BudgetAndInvoiceOccupying =
    [
        ClaimStatus.PendingApproval,
        ClaimStatus.PendingPayment,
        ClaimStatus.Completed
    ];

    /// <summary>占用发票号码的状态：事后稽核造假驳回后预算释放，但发票号继续锁定防止重复报销</summary>
    public static readonly ClaimStatus[] InvoiceOccupying =
    [
        ClaimStatus.PendingApproval,
        ClaimStatus.PendingPayment,
        ClaimStatus.Completed,
        ClaimStatus.AuditRejected
    ];

    /// <summary>允许申请人修改明细与重新提交的状态</summary>
    public static readonly ClaimStatus[] Editable =
    [
        ClaimStatus.Draft,
        ClaimStatus.Rejected,
        ClaimStatus.Withdrawn
    ];

    /// <summary>允许作为审批步骤角色的枚举值（禁止把员工或管理员配成审批人）</summary>
    public static readonly UserRole[] ApproverRoles =
    [
        UserRole.DeptManager,
        UserRole.Finance,
        UserRole.Leader
    ];

    public static bool IsBudgetAndInvoiceOccupying(ClaimStatus status) =>
        status is ClaimStatus.PendingApproval or ClaimStatus.PendingPayment or ClaimStatus.Completed;

    public static bool IsInvoiceOccupying(ClaimStatus status) =>
        status is ClaimStatus.PendingApproval or ClaimStatus.PendingPayment or ClaimStatus.Completed or ClaimStatus.AuditRejected;

    public static bool IsEditable(ClaimStatus status) =>
        status is ClaimStatus.Draft or ClaimStatus.Rejected or ClaimStatus.Withdrawn;
}
