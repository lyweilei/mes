using Platform.Kernel.Modularity;

namespace Platform.Kernel.Permissions;

/// <summary>内核自身的功能权限项（角色与权限、字段管理）。与模块声明的权限项一起出现在权限目录里，前缀 <c>kernel.</c>。</summary>
public static class KernelPermissions
{
    public const string RoleView = "kernel.role.view";

    public const string RoleManage = "kernel.role.manage";

    public const string NumberingView = "kernel.numbering.view";

    public const string NumberingManage = "kernel.numbering.manage";

    public const string FieldManage = "kernel.field.manage";

    /// <summary>查看操作日志（单据变更记录与全局日志），日志不可修改、不可删除，所以没有对应的管理权限。</summary>
    public const string AuditView = "kernel.audit.view";

    /// <summary>发布、修改、删除公共列表视图（F-K03）；个人视图人人可存，不需要此权限。</summary>
    public const string ListViewPublish = "kernel.listview.publish";

    /// <summary>设计业务对象的表单（分组、列数、隐藏、只读、按角色分配，F-K02）。</summary>
    public const string FormManage = "kernel.form.manage";

    /// <summary>查看通知规则（事件 → 接收人）。</summary>
    public const string NotificationRuleView = "kernel.notification_rule.view";

    /// <summary>配置通知规则。</summary>
    public const string NotificationRuleManage = "kernel.notification_rule.manage";

    /// <summary>查看全部审批流程与进度（办理人与发起人不需要此权限就能看自己的；持有 manage 的人同样可看全部）。</summary>
    public const string ApprovalView = "kernel.approval.view";

    /// <summary>配置审批流与租户开关；处理异常挂起的流程（BE-207）。</summary>
    public const string ApprovalManage = "kernel.approval.manage";

    /// <summary>设计打印模板（版面、默认模板、预览，F-K08）；打印本身由各对象声明的打印权限控制。</summary>
    public const string PrintTemplateManage = "kernel.print_template.manage";

    /// <summary>申请租户全量数据导出（业务数据 + 附件，F-O06）；需二次验证，预置租户管理员拥有。</summary>
    public const string TenantExportManage = "kernel.tenant_export.manage";

    /// <summary>权限变更即时生效，本项只给租户管理员（预置角色 admin 隐含全部权限）。</summary>
    public static IReadOnlyList<PermissionDefinition> All { get; } =
    [
        new(RoleView),
        new(RoleManage),
        new(FieldManage),
        new(FormManage),
        new(NumberingView),
        new(NumberingManage),
        new(AuditView),
        new(ListViewPublish),
        new(NotificationRuleView),
        new(NotificationRuleManage),
        new(ApprovalView),
        new(ApprovalManage),
        new(PrintTemplateManage),
        new(TenantExportManage),
    ];
}
