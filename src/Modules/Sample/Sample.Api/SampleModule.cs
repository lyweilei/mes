using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Platform.Kernel.Attachments;
using Platform.Kernel.Modularity;
using Platform.Kernel.Numbering;
using Platform.Kernel.Schemas;
using Platform.Kernel.Workflow;
using Sample.Api.Vouchers;
using Sample.Application.Vouchers;
using Sample.Contracts.Vouchers;
using Sample.Domain.Vouchers;
using Sample.Infrastructure;

namespace Sample.Api;

/// <summary>
/// 样例模块（BE-408「空壳模块接入验证」）：一张表、一个单据，只用来验证新模块接入内核的成本（方案 §10.2 验收标准 2）。
/// 声明了权限、菜单、编码规则、状态机、附件、可扩展业务对象，即自动获得自定义字段、Schema 表单 / 列表、导出、操作日志、跨租户隔离。
/// </summary>
public sealed class SampleModule : IAppModule
{
    public string Code => "sample";

    public IEnumerable<PermissionDefinition> Permissions => SamplePermissions.All;

    /// <summary>菜单：路由 <c>/sample/voucher</c> 对应前端页面 key <c>sample.voucher.list</c>。</summary>
    public IEnumerable<MenuDefinition> Menus =>
    [
        new("sample.root", null, null, null, 900),
        new("sample.voucher", "sample.root", "/sample/voucher", SamplePermissions.VoucherView, 10),
    ];

    /// <summary>样例单据编号可配置规则：默认手工输入。</summary>
    public IEnumerable<NumberingObjectDefinition> NumberingObjects => [new(VoucherObject.Code)];

    /// <summary>状态机（F-K05）：草稿 → 已提交 → 已完成；草稿 / 已提交可取消。每个动作一个功能权限。</summary>
    public IEnumerable<StateMachineDefinition> StateMachines =>
    [
        new(
            VoucherObject.Code,
            VoucherStatuses.Draft,
            VoucherStatuses.All,
            [
                new TransitionDefinition(VoucherActions.Submit, [VoucherStatuses.Draft], VoucherStatuses.Submitted, SamplePermissions.VoucherSubmit),
                new TransitionDefinition(VoucherActions.Complete, [VoucherStatuses.Submitted], VoucherStatuses.Completed, SamplePermissions.VoucherComplete),
                new TransitionDefinition(VoucherActions.Cancel, [VoucherStatuses.Draft, VoucherStatuses.Submitted], VoucherStatuses.Cancelled, SamplePermissions.VoucherCancel),
            ]),
    ];

    /// <summary>样例单据可挂附件：查看随查看权限，上传 / 删除随修改权限。</summary>
    public IEnumerable<AttachmentObjectDefinition> AttachmentObjects =>
    [
        new(VoucherObject.Code, SamplePermissions.VoucherView, SamplePermissions.VoucherUpdate),
    ];

    public IEnumerable<BusinessObjectDefinition> BusinessObjects =>
    [
        new BusinessObjectDefinition(VoucherObject.Code, VoucherObject.TableName)
        {
            SystemFields =
            [
                // 编号是否必填取决于编码规则（手工输入时必填，自动生成时忽略提交的值），由 VoucherService 判定，Schema 里不标必填
                new SystemFieldDefinition(VoucherFields.Code, FieldType.Text)
                {
                    Immutable = true,
                    Filterable = true,
                    Rules = new FieldRules { MaxLength = Voucher.CodeMaxLength },
                },
                new SystemFieldDefinition(VoucherFields.Title, FieldType.Text)
                {
                    Required = true,
                    Filterable = true,
                    Rules = new FieldRules { MaxLength = Voucher.TitleMaxLength },
                },
                new SystemFieldDefinition(VoucherFields.Remark, FieldType.Text)
                {
                    Rules = new FieldRules { MaxLength = Voucher.RemarkMaxLength },
                },

                // 状态只经状态机流转：只读
                new SystemFieldDefinition(VoucherFields.Status, FieldType.Select)
                {
                    ReadOnly = true,
                    Filterable = true,
                    Options = [.. VoucherStatuses.All.Select(value => new FieldOption { Value = value, LabelKey = $"enum.sample.voucher_status.{value}" })],
                },
            ],
        },
    ];

    public void RegisterServices(IServiceCollection services, IConfiguration configuration)
    {
        services.AddSampleInfrastructure();
        services.AddScoped<VoucherService>();
    }

    public void RegisterEndpoints(IEndpointRouteBuilder endpoints)
    {
        endpoints.MapVouchers();
    }

    /// <summary>样例模块没有需要在开通租户时预置的数据。</summary>
    public Task OnTenantProvisionedAsync(TenantProvisionContext context, CancellationToken cancellationToken) => Task.CompletedTask;
}
