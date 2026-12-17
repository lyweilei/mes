using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Platform.Kernel.Modularity;

/// <summary>
/// 业务模块契约（方案 §4.2）。每个业务模块在自己的 <c>*.Api</c> 项目中实现一次，宿主启动时扫描装配。
/// 权限项、菜单、可扩展业务对象、租户初始化数据都由模块自己声明，不写在全局配置里。
/// </summary>
/// <remarks>实现类必须是公开的、具有无参构造函数的非抽象类：它在依赖注入容器建立之前被实例化。</remarks>
public interface IAppModule
{
    /// <summary>模块代码：小写字母与数字，同时作为数据库 schema 名与路由段，如 <c>basedata</c>。</summary>
    string Code { get; }

    /// <summary>功能权限项。代码必须以 <c>{Code}.</c> 开头。</summary>
    IEnumerable<PermissionDefinition> Permissions { get; }

    /// <summary>菜单树节点。代码必须以 <c>{Code}.</c> 开头。</summary>
    IEnumerable<MenuDefinition> Menus { get; }

    /// <summary>可扩展业务对象，注册给元数据内核。代码必须以 <c>{Code}.</c> 开头。</summary>
    IEnumerable<BusinessObjectDefinition> BusinessObjects { get; }

    /// <summary>
    /// 除可扩展业务对象外，另外可单独设定数据范围的对象代码（如不带自定义字段的部门、用户）。角色上按这些代码设置数据范围，
    /// 模块用 <c>IDataScopeProvider</c> 以同一代码取用。代码以 <c>{Code}.</c> 开头。
    /// </summary>
    IEnumerable<string> DataScopeObjects => [];

    /// <summary>可配置编码规则的业务对象（BE-107）。代码以 <c>{Code}.</c> 开头。</summary>
    IEnumerable<Numbering.NumberingObjectDefinition> NumberingObjects => [];

    /// <summary>
    /// 可被自定义引用字段指向的业务对象（BE-110）：对象代码与候选项接口。模块须同时提供同代码的 <c>IReferenceDisplayResolver</c>，
    /// 内核据此校验被引用记录存在、并解析显示名。代码以 <c>{Code}.</c> 开头。
    /// </summary>
    IEnumerable<ReferenceTargetDefinition> ReferenceTargets => [];

    /// <summary>可挂附件的业务对象（BE-109）：允许的类型、大小上限与上传 / 查看权限。代码以 <c>{Code}.</c> 开头。</summary>
    IEnumerable<Attachments.AttachmentObjectDefinition> AttachmentObjects => [];

    /// <summary>单据状态机（BE-201）：状态与流转固化在代码里，租户不可改。对象代码以 <c>{Code}.</c> 开头，每个动作的权限项必须是本模块声明过的。</summary>
    IEnumerable<Workflow.StateMachineDefinition> StateMachines => [];

    /// <summary>可配置审批流的业务对象（BE-206）。代码以 <c>{Code}.</c> 开头；模块须同时注册同代码的 <c>IApprovalCallback</c>。</summary>
    IEnumerable<Approval.ApprovalObjectDefinition> ApprovalObjects => [];

    /// <summary>可配置通知规则的事件（BE-204）。代码以 <c>{Code}.</c> 开头。</summary>
    IEnumerable<Messaging.NotificationEventDefinition> NotificationEvents => [];

    /// <summary>可打印的业务对象（BE-302，F-K08）。代码以 <c>{Code}.</c> 开头；模块须同时注册同代码的 <c>IPrintDataSource</c>，打印权限项必须是本模块声明过的。</summary>
    IEnumerable<Printing.PrintObjectDefinition> PrintObjects => [];

    /// <summary>
    /// 可导入的业务对象（BE-303，F-K09）。代码以 <c>{Code}.</c> 开头，须是本模块已登记的业务对象；模块须同时注册同代码的 <c>IImportHandler</c>，
    /// 导入权限项必须是本模块声明过的。
    /// </summary>
    IEnumerable<Importing.ImportObjectDefinition> ImportObjects => [];

    /// <summary>注册本模块的服务。</summary>
    void RegisterServices(IServiceCollection services, IConfiguration configuration);

    /// <summary>注册本模块的端点，路由前缀 <c>/api/{Code}</c>。</summary>
    void RegisterEndpoints(IEndpointRouteBuilder endpoints);

    /// <summary>租户开通时写入本模块的初始化数据。</summary>
    Task OnTenantProvisionedAsync(TenantProvisionContext context, CancellationToken cancellationToken);
}
