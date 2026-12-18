using Platform.Kernel.Modularity;

namespace Platform.Kernel.Permissions;

/// <summary>内核自带的菜单（系统设置）。内核不是业务模块、没有 <see cref="IAppModule"/>，所以菜单在这里声明，与各模块的菜单一起组装。</summary>
public static class KernelMenus
{
    public const string Root = "kernel.root";

    public const string Role = "kernel.role";

    public const string Numbering = "kernel.numbering";

    public const string Approval = "kernel.approval";

    /// <summary>审批办理（我的待办 / 已办 / 发起），登录即可见；是否有权办理由后端按待办归属判断。</summary>
    public const string ApprovalCenter = "kernel.approval_center";

    /// <summary>异常流程处理（找不到审批人而挂起的流程，管理员打回发起人），需 <c>kernel.approval.manage</c>。</summary>
    public const string ApprovalException = "kernel.approval_exception";

    /// <summary>通知规则配置（事件 → 接收人），需 <c>kernel.notification_rule.view</c>。</summary>
    public const string NotificationRule = "kernel.notification_rule";

    /// <summary>打印模板设计，需 <c>kernel.print_template.manage</c>。</summary>
    public const string PrintTemplate = "kernel.print_template";

    /// <summary>租户全量数据导出（F-O06），需 <c>kernel.tenant_export.manage</c>。</summary>
    public const string TenantExport = "kernel.tenant_export";

    public const string Audit = "kernel.audit";

    public const string Field = "kernel.field";

    public const string Form = "kernel.form";

    /// <summary>目录排在各业务模块之后；页面 key 约定见前端 <c>router/dynamic-routes.ts</c>：<c>/kernel/numbering</c> → <c>kernel.numbering.list</c>。</summary>
    public static IReadOnlyList<MenuDefinition> All { get; } =
    [
        new(Root, null, null, null, 900),
        new(Role, Root, "/kernel/role", KernelPermissions.RoleView, 10),
        new(Numbering, Root, "/kernel/numbering", KernelPermissions.NumberingView, 20),
        new(Approval, Root, "/kernel/approval", KernelPermissions.ApprovalView, 25),
        new(ApprovalCenter, Root, "/kernel/approval-center", null, 22),
        new(ApprovalException, Root, "/kernel/approval-exception", KernelPermissions.ApprovalManage, 26),
        new(NotificationRule, Root, "/kernel/notification-rule", KernelPermissions.NotificationRuleView, 28),
        new(Audit, Root, "/kernel/audit", KernelPermissions.AuditView, 30),
        new(Field, Root, "/kernel/field", KernelPermissions.FieldManage, 40),
        new(Form, Root, "/kernel/form", KernelPermissions.FormManage, 50),
        new(PrintTemplate, Root, "/kernel/print-template", KernelPermissions.PrintTemplateManage, 60),
        new(TenantExport, Root, "/kernel/tenant-export", KernelPermissions.TenantExportManage, 70),
    ];
}
