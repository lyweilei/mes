using System.Text.Json;
using System.Text.Json.Nodes;
using BuildingBlocks.Concurrency;
using BuildingBlocks.Errors;
using Platform.Kernel.Attachments;
using Platform.Kernel.Errors;
using Platform.Kernel.Forms;
using Platform.Kernel.Lists;
using Platform.Kernel.Metadata;
using Platform.Kernel.MultiTenancy;
using Platform.Kernel.Numbering;
using Platform.Kernel.Permissions;
using Platform.Kernel.Schemas;

using FieldError = BuildingBlocks.Errors.FieldError;

namespace Platform.Kernel.Records;

/// <summary>记录服务的内核依赖：各记录对象共用，由 DI 注入后原样传给基类。</summary>
public sealed class RecordServiceDependencies(
    INumberingService numbering,
    IObjectFieldProvider fieldProvider,
    IFieldAccessProvider fieldAccess,
    IFormLayoutProvider formLayouts,
    IEnumerable<IReferenceDisplayResolver> referenceResolvers,
    IAttachmentService attachments,
    IDynamicListService listService,
    ITenantContext tenantContext,
    TimeProvider timeProvider,
    IEnumerable<IListRowScope> rowScopes)
{
    public INumberingService Numbering { get; } = numbering;

    public IObjectFieldProvider FieldProvider { get; } = fieldProvider;

    public IFieldAccessProvider FieldAccess { get; } = fieldAccess;

    public IFormLayoutProvider FormLayouts { get; } = formLayouts;

    public IEnumerable<IReferenceDisplayResolver> ReferenceResolvers { get; } = referenceResolvers;

    public IAttachmentService Attachments { get; } = attachments;

    public IDynamicListService ListService { get; } = listService;

    public ITenantContext TenantContext { get; } = tenantContext;

    public TimeProvider Time { get; } = timeProvider;

    public IEnumerable<IListRowScope> RowScopes { get; } = rowScopes;
}

/// <summary>
/// 「Schema 记录对象」的通用用例（契约 §6）：读取、新增、修改、删除、列表查询——自定义字段值经 <see cref="ExtensionValues"/> 读写，
/// 保存前按表单 Schema 做服务端校验，引用与附件检查，编码规则取号，并发与重复编码兜底，一个命令一个事务。
/// 模块里的记录对象只需继承并提供差异：实体的创建 / 修改 / 取值映射，以及可选的引用检查、可编辑 / 可删除规则、关联显示名。
/// </summary>
/// <typeparam name="TEntity">聚合根，须有 <c>Id</c>、<c>Code</c>、<c>Version</c>、<c>Ext</c>（经 <see cref="Accessors"/> 取）。</typeparam>
public abstract class RecordService<TEntity>(IRecordStore<TEntity> store, RecordServiceDependencies dependencies)
    where TEntity : class
{
    /// <summary>业务对象代码，如 <c>basedata.equipment</c>。</summary>
    protected abstract string ObjectCode { get; }

    /// <summary>预置字段的声明（键与取值类型），用于在校验前先检查请求里的类型。</summary>
    protected abstract IReadOnlyList<RecordInputField> InputFields { get; }

    /// <summary>实体访问器：取主键、编码、版本与自定义字段值。</summary>
    protected abstract RecordAccessors<TEntity> Accessors { get; }

    /// <summary>新增时创建实体并做领域校验；<paramref name="code"/> 自动编号的试算阶段为 <c>"-"</c>。</summary>
    protected abstract Result<TEntity> CreateEntity(RecordValues input, string? code, JsonObject ext, DateTimeOffset now, Guid userId);

    /// <summary>修改实体；请求里没带的字段（<see cref="RecordValues.Has"/> 为假）应保持原值。</summary>
    protected abstract Result UpdateEntity(TEntity item, RecordValues input, JsonObject ext, DateTimeOffset now, Guid userId);

    /// <summary>输出预置字段的值。</summary>
    protected abstract void WriteValues(TEntity item, RecordValueWriter writer);

    /// <summary>新增是否需要在事务内检查引用（<see cref="CheckReferencesAsync"/>）；不需要则省去一次事务。</summary>
    protected virtual bool ChecksReferences => false;

    /// <summary>事务内检查预置字段里的引用（存在、启用等）。<paramref name="existing"/> 为 <see langword="null"/> 表示新增。</summary>
    protected virtual Task<Result> CheckReferencesAsync(RecordValues input, TEntity? existing, CancellationToken cancellationToken) =>
        Task.FromResult(Result.Ok());

    /// <summary>自动编号取号时的分段上下文（如物料编码的分类段）；在取号前、事务之外调用，需要读库时自行开事务。缺省无上下文。</summary>
    protected virtual Task<NumberingContext?> BuildNumberingContextAsync(RecordValues input, CancellationToken cancellationToken) =>
        Task.FromResult<NumberingContext?>(null);

    /// <summary>事务内判定能否修改（如只有草稿可改）。</summary>
    protected virtual Task<Result> CheckEditableAsync(TEntity item, CancellationToken cancellationToken) => Task.FromResult(Result.Ok());

    /// <summary>事务内判定能否删除（如被引用、非草稿不可删）。</summary>
    protected virtual Task<Result> CheckDeletableAsync(TEntity item, CancellationToken cancellationToken) => Task.FromResult(Result.Ok());

    /// <summary>补充预置引用字段的显示名（如设备类型「编号 名称」）；在事务内调用。</summary>
    protected virtual Task AddDisplayAsync(TEntity item, ObjectFieldSet fields, IDictionary<string, JsonElement> display, CancellationToken cancellationToken) =>
        Task.CompletedTask;

    /// <summary>把保存时仓储抛出的对象特有异常（外键冲突等）翻译成业务错误；不认识返回 <see langword="null"/>，异常继续抛出。</summary>
    protected virtual AppError? TranslateSaveFailure(Exception exception) => null;

    /// <summary>表单 Schema（校验提交用）；有子表的对象改用 <c>ObjectFormSchema</c> 带上子表。</summary>
    protected virtual async Task<FormSchema> BuildSchemaAsync(ObjectFieldSet fields, FormMode mode, CancellationToken cancellationToken) =>
        FormSchemaBuilder.Build(fields, mode, await dependencies.FormLayouts.ResolveAsync(ObjectCode, cancellationToken).ConfigureAwait(false));

    /// <summary>读出并检查提交的子表（行自定义字段、引用、附件）；返回的草稿传给 <see cref="CheckDetailsAsync"/> 与 <see cref="ApplyDetails"/>。新增时 <paramref name="existing"/> 为空。缺省无子表。</summary>
    protected virtual Task<Result<object?>> ReadDetailsAsync(IReadOnlyDictionary<string, JsonElement> values, TEntity? existing, CancellationToken cancellationToken) =>
        Task.FromResult(Result.Ok<object?>(NoDetails));

    /// <summary>没有子表时 <see cref="ReadDetailsAsync"/> 的返回值（<c>Result</c> 的值不能为 null）。</summary>
    protected static readonly object NoDetails = new();

    /// <summary>新增是否需要在事务内检查子表（<see cref="CheckDetailsAsync"/>）。</summary>
    protected virtual bool ChecksDetails => false;

    /// <summary>事务内的子表业务校验（目标存在、不重复、新选须启用等）。</summary>
    protected virtual Task<Result> CheckDetailsAsync(object? details, TEntity? existing, CancellationToken cancellationToken) => Task.FromResult(Result.Ok());

    /// <summary>把子表草稿应用到聚合与仓储：新增时在 <c>Add</c> 之后调用，修改时在 <see cref="UpdateEntity"/> 之后调用。</summary>
    protected virtual void ApplyDetails(TEntity item, object? details, bool isNew)
    {
    }

    /// <summary>修改校验用的原子表行值（<see cref="FormSubmission.Validate"/> 的 <c>previousDetails</c>）。</summary>
    protected virtual Task<IReadOnlyDictionary<string, IReadOnlyList<KeyValuePair<Guid, IReadOnlyDictionary<string, JsonElement>>>>?> PreviousDetailsAsync(TEntity item, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyDictionary<string, IReadOnlyList<KeyValuePair<Guid, IReadOnlyDictionary<string, JsonElement>>>>?>(null);

    /// <summary>输出子表的行值与显示名；在事务内调用。</summary>
    protected virtual Task WriteDetailsAsync(TEntity item, RecordDetailOutput output, CancellationToken cancellationToken) => Task.CompletedTask;

    /// <summary>
    /// 保存前的事务内钩子（新增在 <c>Add</c> 之后、修改在 <see cref="UpdateEntity"/> 之后，均在 <c>SaveChanges</c> 之前）：
    /// 做需要和保存一起成败的外部动作（名额检查、平台账号登记等）。返回的补偿动作在之后保存或提交失败时被调用（尽力而为，抛出的异常被吞掉）。
    /// 缺省什么也不做。
    /// </summary>
    protected virtual Task<Result<Func<CancellationToken, Task>>> BeforeSaveAsync(TEntity item, bool isNew, CancellationToken cancellationToken) =>
        Task.FromResult(Result.Ok(NoCompensation));

    /// <summary>不需要补偿时 <see cref="BeforeSaveAsync"/> 的返回值（<c>Result</c> 的值不能为 null）。</summary>
    protected static readonly Func<CancellationToken, Task> NoCompensation = _ => Task.CompletedTask;

    /// <summary>保存前钩子登记的补偿动作；失败后调用，自身的异常不外抛。</summary>
    private static async Task CompensateAsync(Func<CancellationToken, Task>? compensation)
    {
        if (compensation is null)
        {
            return;
        }

        try
        {
            await compensation(CancellationToken.None).ConfigureAwait(false);
        }
        catch (Exception)
        {
            // 补偿尽力而为：原失败比补偿失败更值得返回
        }
    }

    protected RecordServiceDependencies Dependencies => dependencies;

    protected IRecordStore<TEntity> Store => store;

    public async Task<Result<RecordData>> GetAsync(Guid id, CancellationToken cancellationToken)
    {
        if (!dependencies.TenantContext.IsResolved)
        {
            return AuthErrors.SessionExpired;
        }

        var fields = await GetFieldsAsync(cancellationToken).ConfigureAwait(false);
        return await store.ExecuteInTransactionAsync<Result<RecordData>>(
            async token => await store.FindAsync(id, token).ConfigureAwait(false) is { } item && await IsVisibleAsync(id, token).ConfigureAwait(false)
                ? await ToRecordAsync(item, fields, token).ConfigureAwait(false)
                : AppError.NotFound(),
            cancellationToken).ConfigureAwait(false);
    }

    /// <summary>列表查询：筛选、排序、分页全部交给内核动态列表，按对象的列表 Schema 校验。</summary>
    public Task<Result<ListQueryResponse>> QueryAsync(ListQueryRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        return dependencies.ListService.QueryAsync(ObjectCode, request, cancellationToken);
    }

    public async Task<Result<RecordData>> CreateAsync(SaveRecordRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (RequireUser() is { } unauthorized)
        {
            return unauthorized;
        }

        var fields = await GetFieldsAsync(cancellationToken).ConfigureAwait(false);
        var input = new RecordValues(request.Values, InputFields);
        if (input.Problem is not null)
        {
            return input.Problem;
        }

        // 编码方式：手工输入时编码必填，缺失与其余字段错误一并报告；自动方式先校验其余输入再取号，输入有误不白占号
        var mode = await dependencies.Numbering.GetModeAsync(ObjectCode, cancellationToken).ConfigureAwait(false);
        if (mode.IsFailure)
        {
            return mode.Error;
        }

        var validated = FormSubmission.Validate(await BuildSchemaAsync(fields, FormMode.Create, cancellationToken).ConfigureAwait(false), request.Values);
        if (validated.IsFailure)
        {
            var error = validated.Error;
            if (mode.Value == NumberingMode.Manual && string.IsNullOrWhiteSpace(input.Text(Accessors.CodeKey)) && error.Code == CommonErrors.ValidationFailed)
            {
                return AppError.Validation([FieldError.Validation(Accessors.CodeKey, "validation.required"), .. error.FieldErrors]);
            }

            return error;
        }

        var ext = request.Values.TryGetValue(ExtensionValues.ValuesKey, out var submittedExt)
            ? ExtensionValues.Merge([], submittedExt, fields)
            : Result.Ok(new JsonObject());
        if (ext.IsFailure)
        {
            return ext.Error;
        }

        var checkedExt = await CheckExtAsync(fields, ext.Value, null, cancellationToken).ConfigureAwait(false);
        if (checkedExt.IsFailure)
        {
            return checkedExt.Error;
        }

        var details = await ReadDetailsAsync(request.Values, null, cancellationToken).ConfigureAwait(false);
        if (details.IsFailure)
        {
            return details.Error;
        }

        if (ChecksReferences || ChecksDetails)
        {
            var referenced = await store.ExecuteInTransactionAsync(
                async token =>
                {
                    var references = ChecksReferences ? await CheckReferencesAsync(input, default, token).ConfigureAwait(false) : Result.Ok();
                    return references.IsFailure ? references : await CheckDetailsAsync(details.Value, null, token).ConfigureAwait(false);
                },
                cancellationToken).ConfigureAwait(false);
            if (referenced.IsFailure)
            {
                return referenced.Error;
            }
        }

        var now = dependencies.Time.GetUtcNow();
        var userId = dependencies.TenantContext.UserId!.Value; // RequireUser 已确认

        var code = input.Text(Accessors.CodeKey);
        if (mode.Value != NumberingMode.Manual)
        {
            var dryRun = CreateEntity(input, "-", ext.Value, now, userId);
            if (dryRun.IsFailure)
            {
                return dryRun.Error;
            }

            var numberingContext = await BuildNumberingContextAsync(input, cancellationToken).ConfigureAwait(false);
            var resolved = await dependencies.Numbering.ResolveCodeAsync(ObjectCode, code, numberingContext, cancellationToken).ConfigureAwait(false);
            if (resolved.IsFailure)
            {
                return resolved.Error;
            }

            code = resolved.Value;
        }

        var created = CreateEntity(input, code, ext.Value, now, userId);
        if (created.IsFailure)
        {
            return created.Error;
        }

        var item = created.Value;
        var itemCode = Accessors.Code(item);
        Func<CancellationToken, Task>? compensation = null;
        try
        {
            var saved = await store.ExecuteInTransactionAsync<Result<bool>>(
                async token =>
                {
                    if (await store.CodeExistsAsync(itemCode, token).ConfigureAwait(false))
                    {
                        return true;
                    }

                    store.Add(item);
                    ApplyDetails(item, details.Value, true);
                    var before = await BeforeSaveAsync(item, true, token).ConfigureAwait(false);
                    if (before.IsFailure)
                    {
                        store.DiscardPending();
                        return before.Error;
                    }

                    compensation = before.Value;
                    await store.SaveChangesAsync(token).ConfigureAwait(false);
                    return false;
                },
                cancellationToken).ConfigureAwait(false);

            if (saved.IsFailure)
            {
                return saved.Error;
            }

            if (saved.Value)
            {
                return CodeDuplicated(itemCode);
            }
        }
        catch (RecordCodeDuplicatedException)
        {
            store.DiscardPending();
            // 并发新增同一编码：唯一索引兜底
            await CompensateAsync(compensation).ConfigureAwait(false);
            return CodeDuplicated(itemCode);
        }
        catch (Exception exception) when (TranslateSaveFailure(exception) is not null)
        {
            store.DiscardPending();
            await CompensateAsync(compensation).ConfigureAwait(false);
            return TranslateSaveFailure(exception)!;
        }
        catch (Exception)
        {
            store.DiscardPending();
            await CompensateAsync(compensation).ConfigureAwait(false);
            throw;
        }

        return await store.ExecuteInTransactionAsync(token => ToRecordAsync(item, fields, token), cancellationToken).ConfigureAwait(false);
    }

    /// <summary>修改：未提交的字段保持原值（契约 §6.2 要求前端提交全部字段，缺省不视为清空）；编码不可修改。</summary>
    public async Task<Result<RecordData>> UpdateAsync(Guid id, SaveRecordRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (RequireUser() is { } unauthorized)
        {
            return unauthorized;
        }

        var fields = await GetFieldsAsync(cancellationToken).ConfigureAwait(false);
        var schema = await BuildSchemaAsync(fields, FormMode.Edit, cancellationToken).ConfigureAwait(false);
        var input = new RecordValues(request.Values, InputFields);
        if (input.Problem is not null)
        {
            return input.Problem;
        }

        Func<CancellationToken, Task>? compensation = null;
        try
        {
            return await store.ExecuteInTransactionAsync<Result<RecordData>>(
                async token =>
                {
                    if (await store.FindAsync(id, token).ConfigureAwait(false) is not { } item || !await IsVisibleAsync(id, token).ConfigureAwait(false))
                    {
                        return AppError.NotFound();
                    }

                    if (request.Version is not { } version)
                    {
                        return AppError.Validation(FieldError.Validation("version", "validation.required"));
                    }

                    var editable = await CheckEditableAsync(item, token).ConfigureAwait(false);
                    if (editable.IsFailure)
                    {
                        return editable.Error;
                    }

                    // 编码在编辑表单中只读：值与库中相同视为未修改、放行，不同则拒绝（契约 §6.2）；未提交的字段按原值校验
                    var current = await ToRecordAsync(item, fields, token).ConfigureAwait(false);
                    var validated = FormSubmission.Validate(schema, request.Values, current.Values, await PreviousDetailsAsync(item, token).ConfigureAwait(false));
                    if (validated.IsFailure)
                    {
                        return validated.Error;
                    }

                    var itemExt = Accessors.Ext(item);
                    var ext = request.Values.TryGetValue(ExtensionValues.ValuesKey, out var submittedExt)
                        ? ExtensionValues.Merge(itemExt, submittedExt, fields)
                        : Result.Ok(itemExt);
                    if (ext.IsFailure)
                    {
                        return ext.Error;
                    }

                    var checkedExt = await CheckExtAsync(fields, ext.Value, itemExt, token).ConfigureAwait(false);
                    if (checkedExt.IsFailure)
                    {
                        return checkedExt.Error;
                    }

                    var details = await ReadDetailsAsync(request.Values, item, token).ConfigureAwait(false);
                    if (details.IsFailure)
                    {
                        return details.Error;
                    }

                    var referenced = await CheckReferencesAsync(input, item, token).ConfigureAwait(false);
                    if (referenced.IsFailure)
                    {
                        return referenced.Error;
                    }

                    var detailsChecked = await CheckDetailsAsync(details.Value, item, token).ConfigureAwait(false);
                    if (detailsChecked.IsFailure)
                    {
                        return detailsChecked.Error;
                    }

                    var updated = UpdateEntity(item, input, ext.Value, dependencies.Time.GetUtcNow(), dependencies.TenantContext.UserId!.Value); // RequireUser 已确认
                    if (updated.IsFailure)
                    {
                        return updated.Error;
                    }

                    ApplyDetails(item, details.Value, false);
                    var before = await BeforeSaveAsync(item, false, token).ConfigureAwait(false);
                    if (before.IsFailure)
                    {
                        return before.Error;
                    }

                    compensation = before.Value;
                    store.ExpectVersion(item, version);
                    await store.SaveChangesAsync(token).ConfigureAwait(false);
                    return await ToRecordAsync(item, fields, token).ConfigureAwait(false);
                },
                cancellationToken).ConfigureAwait(false);
        }
        catch (ConcurrencyConflictException)
        {
            await CompensateAsync(compensation).ConfigureAwait(false);
            return CommonErrors.ConcurrencyConflict;
        }
        catch (Exception exception) when (TranslateSaveFailure(exception) is not null)
        {
            await CompensateAsync(compensation).ConfigureAwait(false);
            return TranslateSaveFailure(exception)!;
        }
        catch (Exception)
        {
            await CompensateAsync(compensation).ConfigureAwait(false);
            throw;
        }
    }

    /// <summary>删除（物理删除，docs/standards/06 §5）；能否删除由 <see cref="CheckDeletableAsync"/> 判定，并发出现引用由 <see cref="TranslateSaveFailure"/> 兜底。</summary>
    public async Task<Result> DeleteAsync(Guid id, CancellationToken cancellationToken)
    {
        if (RequireUser() is { } unauthorized)
        {
            return unauthorized;
        }

        try
        {
            return await store.ExecuteInTransactionAsync<Result>(
                async token =>
                {
                    if (await store.FindAsync(id, token).ConfigureAwait(false) is not { } item || !await IsVisibleAsync(id, token).ConfigureAwait(false))
                    {
                        return AppError.NotFound();
                    }

                    var deletable = await CheckDeletableAsync(item, token).ConfigureAwait(false);
                    if (deletable.IsFailure)
                    {
                        return deletable.Error;
                    }

                    store.Remove(item);
                    await store.SaveChangesAsync(token).ConfigureAwait(false);
                    return Result.Ok();
                },
                cancellationToken).ConfigureAwait(false);
        }
        catch (ConcurrencyConflictException)
        {
            // 同时被他人删除
            return AppError.NotFound();
        }
        catch (Exception exception) when (TranslateSaveFailure(exception) is not null)
        {
            return TranslateSaveFailure(exception)!;
        }
    }

    /// <summary>记录是否在当前用户的数据范围内；对象没有登记 <see cref="IListRowScope"/> 或范围为全部时总是可见。范围之外按「不存在」处理（404）。</summary>
    protected async Task<bool> IsVisibleAsync(Guid id, CancellationToken cancellationToken)
    {
        var scope = dependencies.RowScopes.FirstOrDefault(item => item.ObjectCode == ObjectCode);
        return scope is null || await scope.GetVisibleIdsAsync(cancellationToken).ConfigureAwait(false) is not { } visible || visible.Contains(id);
    }

    /// <summary>字段清单，已按当前用户的字段权限处理（F-K07）：隐藏的字段不返回、不接受；只读的字段不能改。</summary>
    protected Task<ObjectFieldSet> GetFieldsAsync(CancellationToken cancellationToken) => GetFieldsAsync(ObjectCode, cancellationToken);

    /// <summary>另一个业务对象（如子表行对象）的字段清单，同样按字段权限处理。</summary>
    protected async Task<ObjectFieldSet> GetFieldsAsync(string objectCode, CancellationToken cancellationToken)
    {
        var fields = await dependencies.FieldProvider.GetAsync(objectCode, cancellationToken).ConfigureAwait(false)
            ?? throw new InvalidOperationException($"业务对象 {objectCode} 未登记到元数据内核。");
        return fields.Apply(await dependencies.FieldAccess.GetAsync(objectCode, cancellationToken).ConfigureAwait(false));
    }

    /// <summary>实体转记录数据；在事务内调用。</summary>
    protected async Task<RecordData> ToRecordAsync(TEntity item, ObjectFieldSet fields, CancellationToken cancellationToken)
    {
        var ext = Accessors.Ext(item);
        var display = new Dictionary<string, JsonElement>(StringComparer.Ordinal);
        await AddDisplayAsync(item, fields, display, cancellationToken).ConfigureAwait(false);
        foreach (var (key, name) in await ReferenceExistence.DisplayAsync(dependencies.ReferenceResolvers, fields, ext, cancellationToken).ConfigureAwait(false))
        {
            display[key] = name;
        }

        foreach (var (key, names) in await AttachmentFieldValues.DisplayAsync(dependencies.Attachments, fields, ext, cancellationToken).ConfigureAwait(false))
        {
            display[key] = names;
        }

        var values = new Dictionary<string, JsonElement>(StringComparer.Ordinal);
        WriteValues(item, new RecordValueWriter(values, [.. fields.Fields.Select(field => field.Key)]));
        values[ExtensionValues.ValuesKey] = JsonSerializer.SerializeToElement(ExtensionValues.Visible(ext, fields));
        var detailOutput = new RecordDetailOutput(values);
        await WriteDetailsAsync(item, detailOutput, cancellationToken).ConfigureAwait(false);
        return new RecordData
        {
            Id = Accessors.Id(item),
            Version = Accessors.Version(item),
            Values = values,
            Display = display.Count == 0 ? null : display,
            DetailDisplay = detailOutput.Display.Count == 0 ? null : detailOutput.Display,
            DetailAttrs = detailOutput.Attrs.Count == 0 ? null : detailOutput.Attrs,
        };
    }

    protected AppError? RequireUser() =>
        dependencies.TenantContext.IsResolved && dependencies.TenantContext.UserId is not null ? null : new AppError(AuthErrors.SessionExpired);

    private async Task<Result> CheckExtAsync(ObjectFieldSet fields, JsonObject ext, JsonObject? original, CancellationToken cancellationToken)
    {
        var references = await ReferenceExistence.CheckAsync(dependencies.ReferenceResolvers, fields, ext, original, cancellationToken).ConfigureAwait(false);
        if (references.IsFailure)
        {
            return references.Error;
        }

        return await AttachmentFieldValues.CheckAsync(dependencies.Attachments, ObjectCode, fields, ext, original, cancellationToken).ConfigureAwait(false);
    }

    private static AppError CodeDuplicated(string code) =>
        new(CommonErrors.CodeDuplicated, new Dictionary<string, object?>(StringComparer.Ordinal) { ["code"] = code });
}

/// <summary>实体访问器：基类不依赖实体具体类型。</summary>
/// <param name="Id">主键。</param>
/// <param name="Code">编码。</param>
/// <param name="Version">乐观并发版本（<c>xmin</c>）。</param>
/// <param name="Ext">自定义字段值。</param>
/// <param name="CodeKey">编码字段的键，缺省 <c>code</c>。</param>
public sealed record RecordAccessors<TEntity>(
    Func<TEntity, Guid> Id,
    Func<TEntity, string> Code,
    Func<TEntity, uint> Version,
    Func<TEntity, JsonObject> Ext,
    string CodeKey = "code");
