using System.Text.Json.Nodes;
using BuildingBlocks.Errors;
using BuildingBlocks.Metadata;
using BuildingBlocks.MultiTenancy;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Platform.Kernel;
using Platform.Kernel.Approval;
using Platform.Kernel.Data;
using Platform.Kernel.Importing;
using Platform.Kernel.Jobs;
using Platform.Kernel.Messaging;
using Platform.Kernel.Modularity;
using Platform.Kernel.MultiTenancy;
using Platform.Kernel.Printing;
using Platform.Kernel.Schemas;
using Platform.Kernel.Web;

namespace TenantIsolation.Tests.Probe;

/// <summary>
/// 只存在于本测试程序集的探针模块：宿主按依赖图发现模块，因此它和真实模块一样被装配。
/// 用一组标准的增删改查接口验证跨租户回归框架本身，并提供一个故意泄露的反例接口供执行器自检。
/// </summary>
public sealed class ProbeModule : IAppModule
{
    public const string ModuleCode = "probe";

    public const string ItemObjectCode = "probe.item";

    public string Code => ModuleCode;

    public IEnumerable<PermissionDefinition> Permissions => [];

    public IEnumerable<MenuDefinition> Menus => [];

    /// <summary>探针对象，供元数据内核（BE-008）的跨租户用例与 ext 列审计使用。</summary>
    public IEnumerable<BusinessObjectDefinition> BusinessObjects =>
    [
        new BusinessObjectDefinition(ItemObjectCode, "probe.probe_item")
        {
            SystemFields = [new SystemFieldDefinition("name", FieldType.Text) { Required = true, Filterable = true }],
        },
    ];

    /// <summary>探针审批对象，供审批流（BE-206）的跨租户用例提交审批。</summary>
    public IEnumerable<ApprovalObjectDefinition> ApprovalObjects => [new ApprovalObjectDefinition(ItemObjectCode)];

    /// <summary>探针打印对象，供打印（BE-302）的跨租户用例使用。</summary>
    public IEnumerable<PrintObjectDefinition> PrintObjects => [new PrintObjectDefinition(ItemObjectCode) { Details = [new PrintDetailDefinition("lines")] }];

    /// <summary>探针导入对象，供导入（BE-303）的跨租户用例使用。</summary>
    public IEnumerable<ImportObjectDefinition> ImportObjects => [new ImportObjectDefinition(ItemObjectCode) { KeyField = "name" }];

    /// <summary>探针通知事件，供通知规则（BE-204）的用例触发。</summary>
    public IEnumerable<NotificationEventDefinition> NotificationEvents =>
    [
        new NotificationEventDefinition("probe.item_created")
        {
            ObjectCode = ItemObjectCode,
            HasOwner = true,
            DefaultRecipients = [new NotificationRecipient { Kind = NotificationRecipientKind.Owner }],
        },
    ];

    public void RegisterServices(IServiceCollection services, IConfiguration configuration)
    {
        services.AddScoped<IApprovalCallback, ProbeApprovalCallback>();
        services.AddTenantDbContext<ProbeDbContext>(ModuleCode);
        services.AddScoped<LeakyProbeReader>();
        services.AddProbeEvents();
        services.AddJobHandler<ProbeEchoJob>();
        services.AddPrintDataSource<ProbePrintDataSource>();
        services.AddImportHandler<ProbeImportHandler>();
    }

    public void RegisterEndpoints(IEndpointRouteBuilder endpoints)
    {
        endpoints.MapPost("/items", async (ProbeItemRequest request, ProbeDbContext db, CancellationToken cancellationToken) =>
        {
            var item = new ProbeItem { Name = request.Name };
            await db.ExecuteInTransactionAsync(
                async token =>
                {
                    db.Items.Add(item);
                    await db.SaveChangesAsync(token);
                },
                cancellationToken);
            return Results.Created($"/api/probe/items/{item.Id}", ProbeItemDto.From(item));
        });

        endpoints.MapGet("/items", (ProbeDbContext db, CancellationToken cancellationToken) =>
            db.ExecuteInTransactionAsync(
                async token => Results.Ok(await db.Items.OrderBy(item => item.Id).Select(item => new ProbeItemDto(item.Id, item.Name)).ToListAsync(token)),
                cancellationToken));

        endpoints.MapGet("/items/{id:guid}", (Guid id, ProbeDbContext db, CancellationToken cancellationToken) =>
            db.ExecuteInTransactionAsync(
                async token => await db.Items.FindAsync([id], token) is { } item ? Results.Ok(ProbeItemDto.From(item)) : Results.NotFound(),
                cancellationToken));

        endpoints.MapPut("/items/{id:guid}", (Guid id, ProbeItemRequest request, ProbeDbContext db, CancellationToken cancellationToken) =>
            db.ExecuteInTransactionAsync(
                async token =>
                {
                    if (await db.Items.FindAsync([id], token) is not { } item)
                    {
                        return Results.NotFound();
                    }

                    item.Name = request.Name;
                    await db.SaveChangesAsync(token);
                    return Results.Ok(ProbeItemDto.From(item));
                },
                cancellationToken));

        endpoints.MapDelete("/items/{id:guid}", (Guid id, ProbeDbContext db, CancellationToken cancellationToken) =>
            db.ExecuteInTransactionAsync(
                async token =>
                {
                    if (await db.Items.FindAsync([id], token) is not { } item)
                    {
                        return Results.NotFound();
                    }

                    db.Items.Remove(item);
                    await db.SaveChangesAsync(token);
                    return Results.NoContent();
                },
                cancellationToken));

        endpoints.MapPost("/items/{id:guid}/submit-approval", async (Guid id, IApprovalService approval, CancellationToken cancellationToken) =>
            (await approval.SubmitAsync(ItemObjectCode, id, null, null, cancellationToken)).ToHttpResult());

        // 任务中心（BE-301）：提交一个很快完成的后台任务，供跨租户用例使用
        endpoints.MapPost("/jobs", async (IJobCenter jobs, CancellationToken cancellationToken) =>
        {
            var id = await jobs.EnqueueAsync(
                new JobRequest { Type = ProbeEchoJob.JobType, TitleKey = "ui.probe.title", Payload = new { label = "probe" } },
                cancellationToken);
            return Results.Ok(new { id });
        });

        endpoints.MapPost("/notify", async (INotificationService notifications, Platform.Kernel.MultiTenancy.ITenantContext tenant, CancellationToken cancellationToken) =>
        {
            var sent = await notifications.SendAsync(
                new NotificationRequest { Recipients = [tenant.UserId!.Value], TitleKey = "ui.probe.title", Args = new Dictionary<string, string> { ["n"] = "1" } },
                cancellationToken);
            return Results.Ok(new { sent });
        });

        // 嵌套事务：内层返回失败结果（commitWhen 不成立），外层却返回成功——必须整体回滚并抛出，不能把内层已保存的数据提交掉
        endpoints.MapPost("/nested-failure/{mode}", async (string mode, ProbeDbContext outer, DbContextOptions<ProbeDbContext> options, Platform.Kernel.MultiTenancy.ITenantContext tenant, CancellationToken cancellationToken) =>
            {
                await outer.ExecuteInTransactionAsync<BuildingBlocks.Errors.Result>(
                    async token =>
                    {
                        // join：另一个上下文实例（视为另一个模块）加入外层的事务；reuse：同一个上下文再次进入
                        await using var other = new ProbeDbContext(options, tenant);
                        var inner = mode == "join" ? other : outer;
                        await inner.ExecuteInTransactionAsync<BuildingBlocks.Errors.Result>(
                            async innerToken =>
                            {
                                inner.Items.Add(new ProbeItem { Name = "nested-" + mode });
                                await inner.SaveChangesAsync(innerToken);
                                return new AppError(ProbeApprovalCallback.CallbackFailed);
                            },
                            result => result.IsSuccess,
                            token);
                        return BuildingBlocks.Errors.Result.Ok();
                    },
                    result => result.IsSuccess,
                    cancellationToken);
                return Results.NoContent();
            })
            .ExemptFromTenantIsolation("测试辅助：嵌套事务回滚；数据按租户隔离的行为由 ProbeItem 的其他用例覆盖");

        // 嵌套事务：内层写入后抛出异常，外层捕获并继续返回成功——事务必须只能回滚（抛出而不是静默提交）
        endpoints.MapPost("/nested-exception/{mode}", async (string mode, ProbeDbContext outer, DbContextOptions<ProbeDbContext> options, Platform.Kernel.MultiTenancy.ITenantContext tenant, CancellationToken cancellationToken) =>
            {
                await outer.ExecuteInTransactionAsync<BuildingBlocks.Errors.Result>(
                    async token =>
                    {
                        await using var other = new ProbeDbContext(options, tenant);
                        var inner = mode == "join" ? other : outer;
                        try
                        {
                            await inner.ExecuteInTransactionAsync<BuildingBlocks.Errors.Result>(
                                async innerToken =>
                                {
                                    inner.Items.Add(new ProbeItem { Name = "nested-exception-" + mode });
                                    await inner.SaveChangesAsync(innerToken);
                                    throw new InvalidOperationException("内层写入后抛出异常。");
                                },
                                token);
                        }
                        catch (InvalidOperationException)
                        {
                            // 外层吞掉异常，继续当作成功
                        }

                        return BuildingBlocks.Errors.Result.Ok();
                    },
                    result => result.IsSuccess,
                    cancellationToken);
                return Results.NoContent();
            })
            .ExemptFromTenantIsolation("测试辅助：嵌套事务回滚；数据按租户隔离的行为由 ProbeItem 的其他用例覆盖");

        endpoints.MapPost("/trigger-notification", async (INotificationDispatcher dispatcher, Platform.Kernel.MultiTenancy.ITenantContext tenant, CancellationToken cancellationToken) =>
            Results.Ok(new
            {
                sent = await dispatcher.TriggerAsync("probe.item_created", new NotificationTrigger { RecordLabel = "P-1", OwnerUserId = tenant.UserId }, cancellationToken),
            }))
            .ExemptFromTenantIsolation("测试辅助：触发通知事件；规则的租户隔离由 NotificationRuleIsolationSpec 覆盖");

        endpoints.MapGet("/leaky-items/{id:guid}", async (Guid id, LeakyProbeReader reader, CancellationToken cancellationToken) =>
                await reader.FindNameAsync(id, cancellationToken) is { } name ? Results.Ok(new ProbeItemDto(id, name)) : Results.NotFound())
            .ExemptFromTenantIsolation("QA-001 自检用的反例：故意用 SystemDbContext 绕过租户隔离，验证执行器能发现泄露");
    }

    public Task OnTenantProvisionedAsync(TenantProvisionContext context, CancellationToken cancellationToken) => Task.CompletedTask;
}

/// <summary>审批结果不做任何业务动作。</summary>
public sealed class ProbeApprovalCallback(ProbeDbContext db) : IApprovalCallback
{
    public static readonly ErrorCode CallbackFailed = new("probe.item.callback_failed", ErrorKind.BusinessRule);

    public string ObjectCode => ProbeModule.ItemObjectCode;

    /// <summary>
    /// 真实的跨模块写入：用探针自己的上下文把单据名加上「|approved」。名字以 <c>fail:</c> 开头时写入后返回失败，
    /// 以 <c>throw:</c> 开头时写入后抛出异常——用来验证审批与单据同成同败。
    /// </summary>
    public async Task<BuildingBlocks.Errors.Result> OnApprovedAsync(ApprovalCallbackContext context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        return await db.ExecuteInTransactionAsync<BuildingBlocks.Errors.Result>(
            async token =>
            {
                var item = await db.Items.SingleAsync(candidate => candidate.Id == context.RecordId, token);
                item.Name += "|approved";
                await db.SaveChangesAsync(token);
                if (item.Name.StartsWith("fail:", StringComparison.Ordinal))
                {
                    return new AppError(CallbackFailed);
                }

                return item.Name.StartsWith("throw:", StringComparison.Ordinal)
                    ? throw new InvalidOperationException("回调写入后抛出异常。")
                    : BuildingBlocks.Errors.Result.Ok();
            },
            cancellationToken);
    }

    public Task<BuildingBlocks.Errors.Result> OnRejectedAsync(ApprovalCallbackContext context, CancellationToken cancellationToken) => Task.FromResult(BuildingBlocks.Errors.Result.Ok());

    public Task<BuildingBlocks.Errors.Result> OnWithdrawnAsync(ApprovalCallbackContext context, CancellationToken cancellationToken) => Task.FromResult(BuildingBlocks.Errors.Result.Ok());
}

public sealed record ProbeItemRequest(string Name);

public sealed record ProbeItemDto(Guid Id, string Name)
{
    public static ProbeItemDto From(ProbeItem item) => new(item.Id, item.Name);
}

public sealed class ProbeItem : ITenantOwned, IExtensible
{
    public Guid Id { get; init; } = Guid.CreateVersion7();

    public Guid TenantId { get; private set; }

    public required string Name { get; set; }

    public JsonObject Ext { get; private set; } = new();
}

public sealed class ProbeDbContext(DbContextOptions<ProbeDbContext> options, ITenantContext tenantContext)
    : TenantDbContext(options, tenantContext)
{
    public override string Schema => ProbeModule.ModuleCode;

    public DbSet<ProbeItem> Items => Set<ProbeItem>();

    protected override void ConfigureModel(ModelBuilder modelBuilder) =>
        modelBuilder.Entity<ProbeItem>(entity => entity.HasIndex(item => new { item.TenantId, item.Name }));
}

/// <summary>反例：跨租户读取，只用于证明执行器能发现泄露。真实代码中这种写法会被评审打回。</summary>
[PlatformOperation]
public sealed class LeakyProbeReader(SystemDbContext systemDbContext)
{
    public Task<string?> FindNameAsync(Guid id, CancellationToken cancellationToken) =>
        systemDbContext.Database
            .SqlQuery<string>($"SELECT name AS \"Value\" FROM probe.probe_item WHERE id = {id}")
            .SingleOrDefaultAsync(cancellationToken);
}

/// <summary>探针打印数据源：按 ID 读本租户的探针记录（租户事务内，其他租户的 ID 读不到）。</summary>
public sealed class ProbePrintDataSource(ProbeDbContext db) : IPrintDataSource
{
    public string ObjectCode => ProbeModule.ItemObjectCode;

    public Task<IReadOnlyList<PrintRecord>> LoadAsync(IReadOnlyList<Guid> ids, CancellationToken cancellationToken) =>
        db.ExecuteInTransactionAsync<IReadOnlyList<PrintRecord>>(
            async token => (await db.Items.Where(item => ids.Contains(item.Id)).ToListAsync(token))
                .Select(item => new PrintRecord(item.Id, new Dictionary<string, string?> { ["name"] = item.Name }))
                .ToList(),
            cancellationToken);
}

/// <summary>探针后台任务：上报进度、写一个结果文件与结果摘要，用来验证任务中心的执行链路与租户上下文重建。</summary>
public sealed class ProbeEchoJob(ITenantContext tenant) : IJobHandler
{
    public const string JobType = "probe.echo";

    public string Type => JobType;

    public async Task ExecuteAsync(IJobContext context, CancellationToken cancellationToken)
    {
        // 作业里的租户上下文由 JobRunner 按作业参数重建
        if (tenant.TenantId is not { } tenantId || tenant.UserId is null)
        {
            throw new JobFailedException("ui.kernel.job.error.unexpected");
        }

        await context.ReportProgressAsync(1, 2, cancellationToken);
        using var content = new MemoryStream("probe"u8.ToArray());
        await context.SaveResultFileAsync("probe.txt", "text/plain", content, cancellationToken);
        context.SetResult("{\"tenant\":\"" + tenantId + "\"}");
    }
}

/// <summary>探针导入处理器：名称在本租户内不能重复；落库直接写探针表。</summary>
public sealed class ProbeImportHandler(ProbeDbContext db) : IImportHandler
{
    public static readonly ErrorCode NameDuplicate = new("probe.item.name_duplicate", ErrorKind.BusinessRule);

    public string ObjectCode => ProbeModule.ItemObjectCode;

    public Task<BuildingBlocks.Errors.Result> ValidateAsync(ImportRecord record, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(record);
        var name = record.Values["name"].GetString()!;
        return db.ExecuteInTransactionAsync(
            async token => await db.Items.AnyAsync(item => item.Name == name, token)
                ? BuildingBlocks.Errors.Result.Fail(new AppError(NameDuplicate))
                : BuildingBlocks.Errors.Result.Ok(),
            cancellationToken);
    }

    public Task<BuildingBlocks.Errors.Result> SaveAsync(ImportRecord record, CancellationToken cancellationToken) =>
        SaveAllAsync([record], cancellationToken);

    public Task<BuildingBlocks.Errors.Result> SaveAllAsync(IReadOnlyList<ImportRecord> records, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(records);
        return db.ExecuteInTransactionAsync(
            async token =>
            {
                foreach (var record in records)
                {
                    var name = record.Values["name"].GetString()!;
                    if (await db.Items.AnyAsync(item => item.Name == name, token))
                    {
                        return BuildingBlocks.Errors.Result.Fail(new AppError(NameDuplicate));
                    }

                    db.Items.Add(new ProbeItem { Name = name });
                    await db.SaveChangesAsync(token);
                }

                return BuildingBlocks.Errors.Result.Ok();
            },
            result => result.IsSuccess,
            cancellationToken);
    }
}
