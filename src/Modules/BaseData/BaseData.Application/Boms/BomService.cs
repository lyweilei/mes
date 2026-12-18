using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using BaseData.Contracts.Boms;
using BaseData.Domain.Boms;
using BaseData.Domain.Materials;
using BaseData.Domain.Units;
using BuildingBlocks.Concurrency;
using BuildingBlocks.Errors;
using Platform.Kernel.Approval;
using Platform.Kernel.Errors;
using Platform.Kernel.Forms;
using Platform.Kernel.Lists;
using Platform.Kernel.Metadata;
using Platform.Kernel.MultiTenancy;
using Platform.Kernel.Numbering;
using Platform.Kernel.Permissions;
using Platform.Kernel.Quantities;
using Platform.Kernel.Records;
using Platform.Kernel.Schemas;
using Platform.Kernel.Workflow;

using FieldError = BuildingBlocks.Errors.FieldError;
using RecordValues = Platform.Kernel.Records.RecordValues;

namespace BaseData.Application.Boms;

/// <summary>
/// BOM 用例（F-B06，BE-211）：表头 + 明细子表的整单保存（契约 §4.4、ADR 0057 / 0058 / 0059）。
/// 保存前按表单 Schema（表头与明细行，内核 <see cref="FormSubmission"/>）校验，再做业务校验：父项须是自制件 / 委外件、子项物料须启用、
/// 用量按子项单位舍入（内核 <see cref="QuantityRounding"/>）、禁止循环引用并给出路径。
/// 状态走内核状态机（草稿 → 审核中 → 已生效 → 已失效），生效走审批（租户开关，F-K13）；已生效的新版生效时，同一父项的旧版自动失效。
/// 一个命令一个事务；列表查询走内核动态列表。
/// </summary>
public sealed class BomService(
    IBomRepository repository,
    IBusinessObjectRegistry registry,
    IStateMachineService stateMachine,
    IApprovalService approval,
    RecordServiceDependencies dependencies)
    : RecordService<Bom>(repository, dependencies)
{
    /// <summary>多级展开的层级上限（含）；默认 10 层。</summary>
    public const int MaxLevels = 20;

    public const int DefaultLevels = 10;

    /// <summary>本次请求新增时自动生成的版本号（提交时未填）；由 <see cref="CheckReferencesAsync"/> 在事务内生成，<see cref="CreateEntity"/> 使用。</summary>
    private string? _autoVersionNo;

    /// <summary>本次请求要保存的版本号，供并发冲突（唯一索引）时给出提示。</summary>
    private string? _pendingVersionNo;

    protected override string ObjectCode => BomObject.Code;

    protected override IReadOnlyList<RecordInputField> InputFields { get; } =
    [
        new(BomFields.Code),
        new(BomFields.ParentMaterialId, RecordInputKind.Reference),
        new(BomFields.VersionNo),
        new(BomFields.EffectiveDate),
        new(BomFields.Remark),
    ];

    protected override RecordAccessors<Bom> Accessors { get; } = new(item => item.Id, item => item.Code, item => item.Version, item => item.Ext);

    protected override bool ChecksReferences => true;

    protected override bool ChecksDetails => true;

    protected override Result<Bom> CreateEntity(RecordValues input, string? code, JsonObject ext, DateTimeOffset now, Guid userId) =>
        Bom.Create(
            code, input.Reference(BomFields.ParentMaterialId), _autoVersionNo ?? input.Text(BomFields.VersionNo), ParseDate(input.Text(BomFields.EffectiveDate)),
            input.Text(BomFields.Remark), ext, null, now, userId);

    protected override Result UpdateEntity(Bom item, RecordValues input, JsonObject ext, DateTimeOffset now, Guid userId) =>
        item.Update(
            input.Has(BomFields.ParentMaterialId) ? input.Reference(BomFields.ParentMaterialId) : item.ParentMaterialId,
            input.Has(BomFields.VersionNo) ? input.Text(BomFields.VersionNo) : item.VersionNo,
            input.Has(BomFields.EffectiveDate) ? ParseDate(input.Text(BomFields.EffectiveDate)) : item.EffectiveDate,
            input.Has(BomFields.Remark) ? input.Text(BomFields.Remark) : item.Remark,
            ext,
            now,
            userId);

    protected override void WriteValues(Bom item, RecordValueWriter writer)
    {
        writer.Add(BomFields.Code, item.Code);
        writer.Add(BomFields.ParentMaterialId, item.ParentMaterialId);
        writer.Add(BomFields.VersionNo, item.VersionNo);
        writer.Add(BomFields.EffectiveDate, item.EffectiveDate?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
        writer.Add(BomFields.Status, item.Status);
        writer.Add(BomFields.Remark, item.Remark);
    }

    /// <summary>只有草稿可改，其余返回 <see cref="BomErrors.VersionLocked"/>。</summary>
    protected override Task<Result> CheckEditableAsync(Bom item, CancellationToken cancellationToken) =>
        Task.FromResult<Result>(item.Status == BomStatuses.Draft ? Result.Ok() : new AppError(BomErrors.VersionLocked));

    /// <summary>只有草稿可删（连同明细）；其余状态走失效，留下历史。</summary>
    protected override Task<Result> CheckDeletableAsync(Bom item, CancellationToken cancellationToken) =>
        Task.FromResult<Result>(item.Status == BomStatuses.Draft ? Result.Ok() : new AppError(BomErrors.NotDeletable));

    /// <summary>版本号：新增未填则自动生成（V1、V2…）；同一父项下不能重复。</summary>
    protected override async Task<Result> CheckReferencesAsync(RecordValues input, Bom? existing, CancellationToken cancellationToken)
    {
        var parentId = existing is null || input.Has(BomFields.ParentMaterialId) ? input.Reference(BomFields.ParentMaterialId) : existing.ParentMaterialId;
        var versionNo = existing is null || input.Has(BomFields.VersionNo) ? input.Text(BomFields.VersionNo) : existing.VersionNo;
        _autoVersionNo = null;
        if (existing is null && string.IsNullOrWhiteSpace(versionNo))
        {
            versionNo = _autoVersionNo = await NextVersionNoAsync(parentId ?? Guid.Empty, cancellationToken).ConfigureAwait(false);
        }

        _pendingVersionNo = versionNo;
        return versionNo is not null && parentId is { } parent && await repository.VersionExistsAsync(parent, versionNo.Trim(), existing?.Id, cancellationToken).ConfigureAwait(false)
            ? VersionDuplicated(versionNo)
            : Result.Ok();
    }

    /// <summary>校验用的表单 Schema 带上明细行子表。</summary>
    protected override async Task<FormSchema> BuildSchemaAsync(ObjectFieldSet fields, FormMode mode, CancellationToken cancellationToken) =>
        await ObjectFormSchema.BuildAsync(ObjectCode, mode, registry, Dependencies.FieldProvider, Dependencies.FieldAccess, Dependencies.FormLayouts, cancellationToken).ConfigureAwait(false)
            ?? throw new InvalidOperationException($"业务对象 {ObjectCode} 未登记到元数据内核。");

    /// <summary>读出明细行；<c>lines</c> 未提交视为未修改，提交了就按 <c>id</c> 对比。父项取提交值（修改时缺省沿用原值）。</summary>
    protected override async Task<Result<object?>> ReadDetailsAsync(IReadOnlyDictionary<string, JsonElement> values, Bom? existing, CancellationToken cancellationToken)
    {
        var parentId = existing is null || values.ContainsKey(BomFields.ParentMaterialId)
            ? values.TryGetValue(BomFields.ParentMaterialId, out var parent) && parent.ValueKind == JsonValueKind.String && Guid.TryParse(parent.GetString(), out var parsed) ? parsed : Guid.Empty
            : existing.ParentMaterialId;
        var lineFields = await GetFieldsAsync(BomLineObject.Code, cancellationToken).ConfigureAwait(false);
        var current = existing?.Lines.ToDictionary(line => line.Id) ?? [];
        var submitted = values.TryGetValue(BomFields.Lines, out var lines) && lines.ValueKind != JsonValueKind.Null;
        var drafts = submitted
            ? await ReadLinesAsync(values, current, lineFields, cancellationToken).ConfigureAwait(false)
            : Result.Ok<IReadOnlyList<LineDraft>>([.. (existing?.Lines ?? []).Select((line, index) => LineDraft.From(index, line))]);
        return drafts.IsFailure ? drafts.Error : Result.Ok<object?>(new BomDetails(parentId, drafts.Value, submitted));
    }

    /// <summary>业务校验（父项类型、子项启用、用量舍入、循环引用）；舍入后的行留给 <see cref="ApplyDetails"/>。</summary>
    protected override async Task<Result> CheckDetailsAsync(object? details, Bom? existing, CancellationToken cancellationToken)
    {
        var draft = (BomDetails)details!;
        var prepared = await PrepareAsync(draft.ParentId, draft.Drafts, cancellationToken).ConfigureAwait(false);
        if (prepared.IsFailure)
        {
            return prepared.Error;
        }

        draft.Prepared = prepared.Value;
        return Result.Ok();
    }

    protected override void ApplyDetails(Bom item, object? details, bool isNew)
    {
        var draft = (BomDetails)details!;
        if (isNew)
        {
            AddLines(item, draft.Prepared);
        }
        else if (draft.Submitted)
        {
            ApplyLines(item, draft.Prepared, item.Lines.ToDictionary(line => line.Id));
        }
    }

    protected override async Task<IReadOnlyDictionary<string, IReadOnlyList<KeyValuePair<Guid, IReadOnlyDictionary<string, JsonElement>>>>?> PreviousDetailsAsync(Bom item, CancellationToken cancellationToken) =>
        PreviousLines(item, await GetFieldsAsync(BomLineObject.Code, cancellationToken).ConfigureAwait(false));

    /// <summary>父项显示名：「编码 名称」。</summary>
    protected override async Task AddDisplayAsync(Bom item, ObjectFieldSet fields, IDictionary<string, JsonElement> display, CancellationToken cancellationToken)
    {
        if (!fields.Fields.Any(field => field.Key == BomFields.ParentMaterialId))
        {
            return;
        }

        var materials = await repository.FindMaterialsAsync([item.ParentMaterialId], cancellationToken).ConfigureAwait(false);
        if (materials.TryGetValue(item.ParentMaterialId, out var parent))
        {
            display[BomFields.ParentMaterialId] = JsonSerializer.SerializeToElement(MaterialLabel(parent));
        }
    }

    /// <summary>明细行的值、子项显示名与带出的单位属性（数量精度，前端按它限制输入）。</summary>
    protected override async Task WriteDetailsAsync(Bom item, RecordDetailOutput output, CancellationToken cancellationToken)
    {
        var lineFields = await GetFieldsAsync(BomLineObject.Code, cancellationToken).ConfigureAwait(false);
        var materials = await repository.FindMaterialsAsync([.. item.Lines.Select(line => line.ChildMaterialId).Distinct()], cancellationToken).ConfigureAwait(false);
        var units = await repository.FindUnitsAsync([.. materials.Values.Select(material => material.UomId).Distinct()], cancellationToken).ConfigureAwait(false);

        var rows = new List<Dictionary<string, JsonElement>>();
        var rowDisplay = new Dictionary<string, IReadOnlyDictionary<string, JsonElement>>(StringComparer.Ordinal);
        var rowAttrs = new Dictionary<string, IReadOnlyDictionary<string, IReadOnlyDictionary<string, JsonElement>>>(StringComparer.Ordinal);
        foreach (var line in item.Lines.OrderBy(line => line.LineNo))
        {
            var row = LineValues(line, lineFields);
            row["id"] = JsonSerializer.SerializeToElement(line.Id);
            rows.Add(row);

            var key = line.Id.ToString("D");
            var labels = new Dictionary<string, JsonElement>(StringComparer.Ordinal);
            foreach (var (extKey, name) in await ReferenceExistence.DisplayAsync(Dependencies.ReferenceResolvers, lineFields, line.Ext, cancellationToken).ConfigureAwait(false))
            {
                labels[extKey] = name;
            }

            if (materials.TryGetValue(line.ChildMaterialId, out var child) && lineFields.Fields.Any(field => field.Key == BomLineFields.ChildMaterialId))
            {
                labels[BomLineFields.ChildMaterialId] = JsonSerializer.SerializeToElement(MaterialLabel(child));
                if (units.TryGetValue(child.UomId, out var unit))
                {
                    rowAttrs[key] = new Dictionary<string, IReadOnlyDictionary<string, JsonElement>>(StringComparer.Ordinal) { [BomLineFields.ChildMaterialId] = UnitAttrs(unit) };
                }
            }

            if (labels.Count > 0)
            {
                rowDisplay[key] = labels;
            }
        }

        output.Values[BomFields.Lines] = JsonSerializer.SerializeToElement(rows);
        if (rowDisplay.Count > 0)
        {
            output.Display[BomFields.Lines] = rowDisplay;
        }

        if (rowAttrs.Count > 0)
        {
            output.Attrs[BomFields.Lines] = rowAttrs;
        }
    }

    /// <summary>并发保存时被唯一索引 / 外键拦下的情况（校验之后才发生的冲突）。</summary>
    protected override AppError? TranslateSaveFailure(Exception exception) => exception switch
    {
        BomVersionDuplicatedException => VersionDuplicated(_pendingVersionNo ?? string.Empty),
        BomRelationViolatedException => ReferenceInvalid(),
        _ => null,
    };

    /// <summary>当前用户在该 BOM 当前状态下可执行的动作（详情页按钮据此显示，FE-201）。</summary>
    /// <summary>
    /// 当前用户在指定状态下可执行的动作（列表页按行状态取，不依赖具体记录；状态未知返回空列表）。
    /// </summary>
    public async Task<Result<IReadOnlyList<AvailableAction>>> GetActionsByStatusAsync(string? status, CancellationToken cancellationToken)
    {
        if (!Dependencies.TenantContext.IsResolved)
        {
            return AuthErrors.SessionExpired;
        }

        if (string.IsNullOrWhiteSpace(status))
        {
            return AppError.Validation(FieldError.Validation("status", "validation.required"));
        }

        return await stateMachine.GetAvailableActionsAsync(BomObject.Code, status, cancellationToken).ConfigureAwait(false);
    }

    public async Task<Result<IReadOnlyList<AvailableAction>>> GetActionsAsync(Guid id, CancellationToken cancellationToken)
    {
        if (!Dependencies.TenantContext.IsResolved)
        {
            return AuthErrors.SessionExpired;
        }

        var status = await repository.ExecuteInTransactionAsync(async token => (await repository.FindAsync(id, token).ConfigureAwait(false))?.Status, cancellationToken).ConfigureAwait(false);
        return status is null ? AppError.NotFound() : await stateMachine.GetAvailableActionsAsync(BomObject.Code, status, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// 提交审核：重新校验（物料状态、循环引用可能已变化）→ 草稿 → 审核中；租户开启审批则发起审批，关闭则由有「生效」权限的人直接生效。
    /// 生效时同一父项原来生效的版本自动失效。
    /// </summary>
    public async Task<Result<SubmitBomResponse>> SubmitAsync(Guid id, SubmitBomRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (RequireUser() is { } unauthorized)
        {
            return unauthorized;
        }

        try
        {
            return await repository.ExecuteInTransactionAsync<Result<SubmitBomResponse>>(
                async token =>
                {
                    if (await repository.FindAsync(id, token).ConfigureAwait(false) is not { } bom)
                    {
                        return AppError.NotFound();
                    }

                    var submitted = await stateMachine.FireAsync(BomObject.Code, bom.Id, bom.Status, BomActions.Submit, bom, token).ConfigureAwait(false);
                    if (submitted.IsFailure)
                    {
                        return submitted.Error;
                    }

                    var checkedStructure = await CheckForReleaseAsync(bom, token).ConfigureAwait(false);
                    if (checkedStructure.IsFailure)
                    {
                        return checkedStructure.Error;
                    }

                    var now = Dependencies.Time.GetUtcNow();
                    var userId = Dependencies.TenantContext.UserId!.Value;
                    bom.SetStatus(submitted.Value.To, now, userId);

                    if (await approval.IsEnabledAsync(BomObject.Code, token).ConfigureAwait(false))
                    {
                        await repository.SaveChangesAsync(token).ConfigureAwait(false);
                        var started = await approval.SubmitAsync(BomObject.Code, bom.Id, bom.Code, request.DepartmentId, token).ConfigureAwait(false);
                        return started.IsFailure
                            ? started.Error
                            : new SubmitBomResponse { Status = bom.Status, ApprovalInstanceId = started.Value.InstanceId, ApprovalStatus = started.Value.Status };
                    }

                    // 审批关闭：由当前用户直接生效，需要「生效」动作的权限
                    var approved = await stateMachine.FireAsync(BomObject.Code, bom.Id, bom.Status, BomActions.Approve, bom, token).ConfigureAwait(false);
                    if (approved.IsFailure)
                    {
                        return approved.Error;
                    }

                    await ActivateAsync(bom, approved.Value.To, token).ConfigureAwait(false);
                    await repository.SaveChangesAsync(token).ConfigureAwait(false);
                    return new SubmitBomResponse { Status = bom.Status };
                },
                result => result.IsSuccess,
                cancellationToken).ConfigureAwait(false);
        }
        catch (ConcurrencyConflictException)
        {
            return CommonErrors.ConcurrencyConflict;
        }
        catch (BomActiveConflictException)
        {
            return CommonErrors.ConcurrencyConflict;
        }
    }

    /// <summary>失效：已生效 → 已失效（该父项此后没有生效的 BOM，直到新版生效）。</summary>
    public async Task<Result<RecordData>> DeactivateAsync(Guid id, CancellationToken cancellationToken)
    {
        if (RequireUser() is { } unauthorized)
        {
            return unauthorized;
        }

        var fields = await GetFieldsAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            return await repository.ExecuteInTransactionAsync<Result<RecordData>>(
                async token =>
                {
                    if (await repository.FindAsync(id, token).ConfigureAwait(false) is not { } bom)
                    {
                        return AppError.NotFound();
                    }

                    var fired = await stateMachine.FireAsync(BomObject.Code, bom.Id, bom.Status, BomActions.Deactivate, bom, token).ConfigureAwait(false);
                    if (fired.IsFailure)
                    {
                        return fired.Error;
                    }

                    bom.SetStatus(fired.Value.To, Dependencies.Time.GetUtcNow(), Dependencies.TenantContext.UserId!.Value);
                    await repository.SaveChangesAsync(token).ConfigureAwait(false);
                    return await ToRecordAsync(bom, fields, token).ConfigureAwait(false);
                },
                result => result.IsSuccess,
                cancellationToken).ConfigureAwait(false);
        }
        catch (ConcurrencyConflictException)
        {
            return CommonErrors.ConcurrencyConflict;
        }
    }

    /// <summary>新建版本：复制已生效 / 已失效的 BOM 的表头与全部明细，得到一个草稿（编码按编码规则新取，版本号取请求的或下一个空闲的）。</summary>
    public async Task<Result<RecordData>> CreateVersionAsync(Guid id, CreateBomVersionRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (RequireUser() is { } unauthorized)
        {
            return unauthorized;
        }

        var fields = await GetFieldsAsync(cancellationToken).ConfigureAwait(false);
        var source = await repository.ExecuteInTransactionAsync(
            async token => await repository.FindAsync(id, token).ConfigureAwait(false) is { } found ? Snapshot.From(found) : null,
            cancellationToken).ConfigureAwait(false);
        if (source is null)
        {
            return AppError.NotFound();
        }

        if (source.Status is not (BomStatuses.Active or BomStatuses.Inactive))
        {
            return new AppError(BomErrors.CannotCreateVersion);
        }

        var versionNo = string.IsNullOrWhiteSpace(request.VersionNo)
            ? await NextVersionNoAsync(source.ParentMaterialId, cancellationToken).ConfigureAwait(false)
            : request.VersionNo.Trim();

        var mode = await Dependencies.Numbering.GetModeAsync(BomObject.Code, cancellationToken).ConfigureAwait(false);
        if (mode.IsFailure)
        {
            return mode.Error;
        }

        // 手工编码方式没有可复制的编码：新版本沿用「原编码-版本号」避免与原件冲突（用户可在草稿期间之外不再改编码，故按规则自动生成时才由规则决定）
        var requested = mode.Value == NumberingMode.Manual ? VersionCode(source.Code, source.VersionNo, versionNo) : null;
        var now = Dependencies.Time.GetUtcNow();
        var userId = Dependencies.TenantContext.UserId!.Value;
        var resolved = await Dependencies.Numbering.ResolveCodeAsync(BomObject.Code, requested, null, cancellationToken).ConfigureAwait(false);
        if (resolved.IsFailure)
        {
            return resolved.Error;
        }

        var created = Bom.Create(resolved.Value, source.ParentMaterialId, versionNo, null, source.Remark, (JsonObject)source.Ext.DeepClone(), source.Id, now, userId);
        if (created.IsFailure)
        {
            return created.Error;
        }

        var bom = created.Value;
        foreach (var line in source.Lines)
        {
            bom.AddLine(BomLine.Create(line.ChildMaterialId, line.Qty, line.LossRate, line.IsKeyPart, line.Remark, (JsonObject)line.Ext.DeepClone()));
        }

        bom.Renumber([.. bom.Lines]);
        try
        {
            var conflict = await repository.ExecuteInTransactionAsync<AppError?>(
                async token =>
                {
                    if (await repository.CodeExistsAsync(bom.Code, token).ConfigureAwait(false))
                    {
                        return CodeDuplicated(bom.Code);
                    }

                    if (await repository.VersionExistsAsync(bom.ParentMaterialId, bom.VersionNo, null, token).ConfigureAwait(false))
                    {
                        return VersionDuplicated(bom.VersionNo);
                    }

                    repository.Add(bom);
                    foreach (var line in bom.Lines)
                    {
                        repository.AddLine(line);
                    }

                    await repository.SaveChangesAsync(token).ConfigureAwait(false);
                    return null;
                },
                cancellationToken).ConfigureAwait(false);
            if (conflict is not null)
            {
                return conflict;
            }
        }
        catch (BomCodeDuplicatedException)
        {
            return CodeDuplicated(bom.Code);
        }
        catch (BomVersionDuplicatedException)
        {
            return VersionDuplicated(bom.VersionNo);
        }
        catch (BomRelationViolatedException)
        {
            return ReferenceInvalid();
        }

        return await repository.ExecuteInTransactionAsync<Result<RecordData>>(
            async token => await ToRecordAsync(bom, fields, token).ConfigureAwait(false),
            cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// 审批结果回调（<c>BomApprovalCallback</c>）：通过 → 生效（同一父项旧版失效）；驳回 / 撤回 → 回到草稿。
    /// 在审批事务内执行，失败则审批一并回滚；状态流转用系统触发（审批人不一定有 BOM 的动作权限，ADR 0053 #7）。
    /// </summary>
    public async Task<Result> ApplyApprovalResultAsync(Guid id, string action, CancellationToken cancellationToken)
    {
        try
        {
            return await repository.ExecuteInTransactionAsync<Result>(
                async token =>
                {
                    if (await repository.FindAsync(id, token).ConfigureAwait(false) is not { } bom)
                    {
                        return AppError.NotFound();
                    }

                    var fired = await stateMachine.FireAsSystemAsync(BomObject.Code, bom.Id, bom.Status, action, bom, token).ConfigureAwait(false);
                    if (fired.IsFailure)
                    {
                        return fired.Error;
                    }

                    if (action == BomActions.Approve)
                    {
                        // 审核期间物料状态、其他 BOM 的生效情况可能变了：生效前再校验一遍
                        var checkedStructure = await CheckForReleaseAsync(bom, token).ConfigureAwait(false);
                        if (checkedStructure.IsFailure)
                        {
                            return checkedStructure.Error;
                        }

                        await ActivateAsync(bom, fired.Value.To, token).ConfigureAwait(false);
                    }
                    else
                    {
                        bom.SetStatus(fired.Value.To, Dependencies.Time.GetUtcNow(), Dependencies.TenantContext.UserId ?? bom.UpdatedBy);
                    }

                    await repository.SaveChangesAsync(token).ConfigureAwait(false);
                    return Result.Ok();
                },
                result => result.IsSuccess,
                cancellationToken).ConfigureAwait(false);
        }
        catch (ConcurrencyConflictException)
        {
            return CommonErrors.ConcurrencyConflict;
        }
        catch (BomActiveConflictException)
        {
            return CommonErrors.ConcurrencyConflict;
        }
    }

    /// <summary>多级展开：从该 BOM 起向下，子项沿各自生效的 BOM 继续（递归 CTE）；<paramref name="quantity"/> 为根的数量基数（默认 1）。</summary>
    public async Task<Result<BomExpandResponse>> ExpandAsync(Guid id, int? levels, string? quantity, CancellationToken cancellationToken)
    {
        if (!Dependencies.TenantContext.IsResolved)
        {
            return AuthErrors.SessionExpired;
        }

        var depth = levels ?? DefaultLevels;
        if (depth is < 1 or > MaxLevels)
        {
            return AppError.Validation(FieldError.Validation("levels", "validation.range", new Dictionary<string, object?>(StringComparer.Ordinal) { ["min"] = 1, ["max"] = MaxLevels }));
        }

        decimal root = 1m;
        if (!string.IsNullOrWhiteSpace(quantity)
            && (!decimal.TryParse(quantity, NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out root) || root <= 0 || root > BomLine.QuantityMax))
        {
            return AppError.Validation(FieldError.Validation("quantity", "validation.invalid"));
        }

        var fields = await GetBomFieldsAsync(cancellationToken).ConfigureAwait(false);
        if (!fields.Line.Fields.Any(field => field.Key == BomLineFields.ChildMaterialId))
        {
            return new AppError(PermErrors.FunctionDenied);
        }

        var showQty = fields.Line.Fields.Any(field => field.Key == BomLineFields.Qty);
        var showLoss = fields.Line.Fields.Any(field => field.Key == BomLineFields.LossRate);
        var showKey = fields.Line.Fields.Any(field => field.Key == BomLineFields.IsKeyPart);
        return await repository.ExecuteInTransactionAsync<Result<BomExpandResponse>>(
            async token =>
            {
                if (await repository.FindAsync(id, token).ConfigureAwait(false) is not { } bom)
                {
                    return AppError.NotFound();
                }

                var rows = await repository.ExpandAsync(bom.Id, depth, root, token).ConfigureAwait(false);
                var materials = await repository.FindMaterialsAsync([.. rows.Select(row => row.MaterialId).Append(bom.ParentMaterialId).Distinct()], token).ConfigureAwait(false);
                var units = await repository.FindUnitsAsync([.. materials.Values.Select(material => material.UomId).Distinct()], token).ConfigureAwait(false);
                if (!materials.TryGetValue(bom.ParentMaterialId, out var parent))
                {
                    return AppError.NotFound();
                }

                // SQL 里把累计用量封顶在 CumulativeLimit：到顶说明真实值已超出可表示范围，返回受控错误而不是让物化失败
                if (showQty && showLoss && rows.Any(row => row.CumulativeQty >= BomLine.CumulativeLimit))
                {
                    return new AppError(BomErrors.QuantityOverflow);
                }

                var nodes = new List<BomExpandNode>(rows.Count);
                foreach (var row in rows)
                {
                    var material = materials[row.MaterialId];
                    var unit = units[material.UomId];
                    nodes.Add(new BomExpandNode
                    {
                        Key = row.Key,
                        ParentKey = row.ParentKey,
                        Level = row.Level,
                        BomId = row.BomId,
                        LineNo = row.LineNo,
                        MaterialId = material.Id,
                        MaterialCode = material.Code,
                        MaterialName = material.Name,
                        Spec = material.Spec,
                        MaterialType = material.MaterialType,
                        UomName = unit.Name,
                        Qty = showQty ? Wire(row.Qty) : null,
                        LossRate = showLoss ? Wire(row.LossRate) : null,
                        IsKeyPart = showKey ? row.IsKeyPart : null,
                        // 累计用量由用量与损耗率推出，任一不可见就不给，否则能反推出被隐藏的值
                        CumulativeQty = showQty && showLoss ? Wire(QuantityRounding.Round(row.CumulativeQty, unit.Scale, unit.Rounding)) : null,
                        HasChildren = row.HasChildren,
                        Truncated = row.Truncated,
                    });
                }

                return new BomExpandResponse
                {
                    BomId = bom.Id,
                    ParentMaterialId = parent.Id,
                    ParentMaterialCode = parent.Code,
                    ParentMaterialName = parent.Name,
                    Quantity = Wire(root),
                    Levels = depth,
                    Nodes = nodes,
                };
            },
            cancellationToken).ConfigureAwait(false);
    }

    /// <summary>反查：某物料被哪些 BOM 使用（<paramref name="levels"/> &gt; 1 时继续向上找使用了这些父项的 BOM，向上只沿生效 BOM）。</summary>
    public async Task<Result<BomWhereUsedResponse>> WhereUsedAsync(Guid materialId, int? levels, string? status, int? page, int? pageSize, CancellationToken cancellationToken)
    {
        if (!Dependencies.TenantContext.IsResolved)
        {
            return AuthErrors.SessionExpired;
        }

        var depth = levels ?? 1;
        if (depth is < 1 or > MaxLevels)
        {
            return AppError.Validation(FieldError.Validation("levels", "validation.range", new Dictionary<string, object?>(StringComparer.Ordinal) { ["min"] = 1, ["max"] = MaxLevels }));
        }

        if (!string.IsNullOrWhiteSpace(status) && !BomStatuses.All.Contains(status))
        {
            return AppError.Validation(FieldError.Validation("status", "validation.option_invalid"));
        }

        var fields = await GetBomFieldsAsync(cancellationToken).ConfigureAwait(false);
        if (!fields.Header.Fields.Any(field => field.Key == BomFields.ParentMaterialId))
        {
            return new AppError(PermErrors.FunctionDenied);
        }

        var showQty = fields.Line.Fields.Any(field => field.Key == BomLineFields.Qty);
        var showLoss = fields.Line.Fields.Any(field => field.Key == BomLineFields.LossRate);
        var showKey = fields.Line.Fields.Any(field => field.Key == BomLineFields.IsKeyPart);
        var (currentPage, size) = Paging.Normalize(page, pageSize);
        return await repository.ExecuteInTransactionAsync<Result<BomWhereUsedResponse>>(
            async token =>
            {
                if (!(await repository.FindMaterialsAsync([materialId], token).ConfigureAwait(false)).ContainsKey(materialId))
                {
                    return AppError.NotFound();
                }

                var (rows, total) = await repository.WhereUsedAsync(materialId, depth, string.IsNullOrWhiteSpace(status) ? null : status, currentPage, size, token).ConfigureAwait(false);
                return new BomWhereUsedResponse
                {
                    MaterialId = materialId,
                    Items =
                    [
                        .. rows.Select(row => new BomWhereUsedItem
                        {
                            Level = row.Level,
                            BomId = row.BomId,
                            BomCode = row.BomCode,
                            VersionNo = row.VersionNo,
                            Status = row.Status,
                            ParentMaterialId = row.ParentMaterialId,
                            ParentMaterialCode = row.ParentMaterialCode,
                            ParentMaterialName = row.ParentMaterialName,
                            LineNo = row.LineNo,
                            Qty = showQty ? Wire(row.Qty) : null,
                            LossRate = showLoss ? Wire(row.LossRate) : null,
                            IsKeyPart = showKey ? row.IsKeyPart : null,
                        }),
                    ],
                    Total = total,
                    Page = currentPage,
                    PageSize = size,
                };
            },
            cancellationToken).ConfigureAwait(false);
    }

    /// <summary>生效：写入状态，同一父项原来生效的版本自动失效（F-B06 规则 3、4；新版生效、旧版失效）。</summary>
    private async Task ActivateAsync(Bom bom, string newStatus, CancellationToken cancellationToken)
    {
        var now = Dependencies.Time.GetUtcNow();
        var userId = Dependencies.TenantContext.UserId ?? bom.UpdatedBy;
        var previousActive = await repository.FindActiveByParentAsync(bom.ParentMaterialId, bom.Id, cancellationToken).ConfigureAwait(false);
        foreach (var previous in previousActive)
        {
            previous.SetStatus(BomStatuses.Inactive, now, userId);
        }

        if (previousActive.Count > 0)
        {
            // 部分唯一索引不可延迟：先把旧版落库为失效，再让新版生效，不依赖 EF 的更新顺序
            await repository.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        }

        bom.SetStatus(newStatus, now, userId);
    }

    /// <summary>提交 / 生效前对已保存的 BOM 再做一遍完整校验（物料状态、父项类型、循环引用）。</summary>
    private async Task<Result> CheckForReleaseAsync(Bom bom, CancellationToken cancellationToken)
    {
        // 先取结构锁再读生效图：与另一个并发的生效串行，后者读到前者已提交的结果，环才查得出来
        await repository.LockStructureAsync(Dependencies.TenantContext.TenantId!.Value, cancellationToken).ConfigureAwait(false);

        if (bom.Lines.Count == 0)
        {
            return AppError.Validation(FieldError.Validation(BomFields.Lines, "validation.min_rows", new Dictionary<string, object?>(StringComparer.Ordinal) { ["min"] = 1 }));
        }

        var prepared = await PrepareAsync(bom.ParentMaterialId, [.. bom.Lines.Select((line, index) => LineDraft.From(index, line))], cancellationToken).ConfigureAwait(false);
        return prepared.IsFailure ? prepared.Error : Result.Ok();
    }

    /// <summary>
    /// 业务校验：父项类型、子项存在且启用、用量按子项单位舍入（舍入后须大于 0）、循环引用（返回路径）。在事务内调用。
    /// 所有行级问题一并返回，字段路径 <c>lines[i].xxx</c>。
    /// </summary>
    private async Task<Result<IReadOnlyList<PreparedLine>>> PrepareAsync(Guid parentMaterialId, IReadOnlyList<LineDraft> drafts, CancellationToken cancellationToken)
    {
        var ids = drafts.Select(draft => draft.ChildMaterialId).Append(parentMaterialId).Where(id => id != Guid.Empty).Distinct().ToList();
        var materials = await repository.FindMaterialsAsync(ids, cancellationToken).ConfigureAwait(false);
        var units = await repository.FindUnitsAsync([.. materials.Values.Select(material => material.UomId).Distinct()], cancellationToken).ConfigureAwait(false);

        var errors = new List<FieldError>();
        if (!materials.TryGetValue(parentMaterialId, out var parent))
        {
            errors.Add(FieldError.Validation(BomFields.ParentMaterialId, "validation.reference_invalid"));
        }
        else if (parent.MaterialType is not (MaterialTypes.SelfMade or MaterialTypes.Outsourced))
        {
            errors.Add(FieldError.FromCode(BomFields.ParentMaterialId, BomErrors.InvalidParent));
        }
        else if (parent.Status != MaterialStatuses.Active)
        {
            // 只有「启用」的物料可被 BOM 选用（PRD F-B03），父项同样；审核期间父项被停用时，生效前的再校验也会拦住
            errors.Add(FieldError.FromCode(BomFields.ParentMaterialId, CommonErrors.RecordDisabled, new Dictionary<string, object?>(StringComparer.Ordinal) { ["name"] = parent.Name }));
        }

        var prepared = new List<PreparedLine>(drafts.Count);
        foreach (var draft in drafts)
        {
            var path = $"{BomFields.Lines}[{draft.Index}]";
            if (!materials.TryGetValue(draft.ChildMaterialId, out var child))
            {
                errors.Add(FieldError.Validation($"{path}.{BomLineFields.ChildMaterialId}", "validation.reference_invalid"));
                continue;
            }

            if (child.Status != MaterialStatuses.Active)
            {
                errors.Add(FieldError.FromCode($"{path}.{BomLineFields.ChildMaterialId}", CommonErrors.RecordDisabled, new Dictionary<string, object?>(StringComparer.Ordinal) { ["name"] = child.Name }));
                continue;
            }

            var unit = units[child.UomId];
            var qty = QuantityRounding.Round(draft.Qty, unit.Scale, unit.Rounding);
            if (qty <= 0)
            {
                errors.Add(FieldError.FromCode($"{path}.{BomLineFields.Qty}", BomErrors.QuantityTooSmall, new Dictionary<string, object?>(StringComparer.Ordinal) { ["scale"] = unit.Scale }));
                continue;
            }

            prepared.Add(new PreparedLine(draft, qty));
        }

        if (errors.Count > 0)
        {
            return AppError.Validation(errors);
        }

        var childIds = drafts.Select(draft => draft.ChildMaterialId).ToList();
        var structure = await repository.GetActiveStructureAsync([.. childIds.Distinct()], cancellationToken).ConfigureAwait(false);
        if (BomCycleDetector.FindCycle(parentMaterialId, childIds, structure) is { } cycle)
        {
            var missing = cycle.Where(id => !materials.ContainsKey(id)).Distinct().ToList();
            var all = missing.Count == 0
                ? materials
                : materials.Concat(await repository.FindMaterialsAsync(missing, cancellationToken).ConfigureAwait(false)).ToDictionary(pair => pair.Key, pair => pair.Value);
            var text = string.Join(" → ", cycle.Select(id => all.TryGetValue(id, out var material) ? material.Code : id.ToString("D")));
            var index = drafts.First(draft => draft.ChildMaterialId == cycle[1]).Index;
            return AppError.Validation(FieldError.FromCode($"{BomFields.Lines}[{index}].{BomLineFields.ChildMaterialId}", BomErrors.CircularReference, new Dictionary<string, object?>(StringComparer.Ordinal) { ["path"] = text }));
        }

        return prepared;
    }

    private void AddLines(Bom bom, IReadOnlyList<PreparedLine> prepared)
    {
        var created = new List<BomLine>(prepared.Count);
        foreach (var line in prepared)
        {
            var entity = BomLine.Create(line.Draft.ChildMaterialId, line.Qty, line.Draft.LossRate, line.Draft.IsKeyPart, line.Draft.Remark, line.Draft.Ext);
            bom.AddLine(entity);
            repository.AddLine(entity);
            created.Add(entity);
        }

        bom.Renumber(created);
    }

    /// <summary>按 <c>id</c> 对比后应用到聚合：新增、修改、删除，并按提交顺序重排行号。</summary>
    private void ApplyLines(Bom bom, IReadOnlyList<PreparedLine> prepared, Dictionary<Guid, BomLine> existing)
    {
        var keep = prepared.Where(line => line.Draft.Id is not null).Select(line => line.Draft.Id!.Value).ToHashSet();
        foreach (var removed in existing.Where(pair => !keep.Contains(pair.Key)).Select(pair => pair.Value).ToList())
        {
            bom.RemoveLine(removed);
            repository.RemoveLine(removed);
        }

        var ordered = new List<BomLine>(prepared.Count);
        foreach (var line in prepared)
        {
            if (line.Draft.Id is { } lineId)
            {
                var entity = existing[lineId];
                entity.Update(line.Draft.ChildMaterialId, line.Qty, line.Draft.LossRate, line.Draft.IsKeyPart, line.Draft.Remark, line.Draft.Ext);
                ordered.Add(entity);
            }
            else
            {
                var entity = BomLine.Create(line.Draft.ChildMaterialId, line.Qty, line.Draft.LossRate, line.Draft.IsKeyPart, line.Draft.Remark, line.Draft.Ext);
                bom.AddLine(entity);
                repository.AddLine(entity);
                ordered.Add(entity);
            }
        }

        bom.Renumber(ordered);
    }

    /// <summary>读出提交的明细行。行的值缺省时（只在修改既有行时）保持原值；<c>ext</c> 与既有行的自定义字段值合并。</summary>
    private async Task<Result<IReadOnlyList<LineDraft>>> ReadLinesAsync(
        IReadOnlyDictionary<string, JsonElement> values, Dictionary<Guid, BomLine> existing, ObjectFieldSet lineFields, CancellationToken cancellationToken)
    {
        if (!values.TryGetValue(BomFields.Lines, out var element) || element.ValueKind == JsonValueKind.Null)
        {
            return Result.Ok<IReadOnlyList<LineDraft>>([]);
        }

        var rows = DetailRows.Read(element) ?? throw new InvalidOperationException("明细行的形态应已由表单校验保证。");
        var drafts = new List<LineDraft>(rows.Count);
        for (var index = 0; index < rows.Count; index++)
        {
            var (id, row) = rows[index];
            existing.TryGetValue(id ?? Guid.Empty, out var original);

            var storedExt = original?.Ext ?? [];
            var ext = row.TryGetProperty(ExtensionValues.ValuesKey, out var submittedExt)
                ? ExtensionValues.Merge(storedExt, submittedExt, lineFields)
                : Result.Ok(storedExt);
            if (ext.IsFailure)
            {
                return ext.Error;
            }

            var extReferences = await ReferenceExistence.CheckAsync(Dependencies.ReferenceResolvers, lineFields, ext.Value, original?.Ext, cancellationToken).ConfigureAwait(false);
            if (extReferences.IsFailure)
            {
                return extReferences.Error;
            }

            drafts.Add(new LineDraft(
                index,
                id,
                Property(row, BomLineFields.ChildMaterialId, out var hasChild) is { } childText && Guid.TryParse(childText, out var childId) ? childId : hasChild ? Guid.Empty : original?.ChildMaterialId ?? Guid.Empty,
                Decimal(row, BomLineFields.Qty) ?? original?.Qty ?? 0m,
                row.TryGetProperty(BomLineFields.LossRate, out _) ? Decimal(row, BomLineFields.LossRate) ?? 0m : original?.LossRate ?? 0m, // 显式清空（null / 空串）按 0，省略才沿用原值
                row.TryGetProperty(BomLineFields.IsKeyPart, out var key) && key.ValueKind is JsonValueKind.True or JsonValueKind.False ? key.GetBoolean() : original?.IsKeyPart ?? false,
                row.TryGetProperty(BomLineFields.Remark, out var remark) ? (remark.ValueKind == JsonValueKind.String ? remark.GetString() : null) : original?.Remark,
                ext.Value));
        }

        return drafts;

        static string? Property(JsonElement row, string name, out bool present)
        {
            present = row.TryGetProperty(name, out var value) && value.ValueKind != JsonValueKind.Null;
            return present && value.ValueKind == JsonValueKind.String ? value.GetString() : null;
        }

        static decimal? Decimal(JsonElement row, string name) =>
            row.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String
            && decimal.TryParse(value.GetString(), NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var number)
                ? number
                : null;
    }

    private static DateOnly? ParseDate(string? text) =>
        text is not null && DateOnly.TryParseExact(text, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date) ? date : null;

    /// <summary>表头与明细行的字段清单（展开 / 反查按字段权限决定输出哪些列）。</summary>
    private async Task<BomFieldSets> GetBomFieldsAsync(CancellationToken cancellationToken) =>
        new(await GetFieldsAsync(cancellationToken).ConfigureAwait(false), await GetFieldsAsync(BomLineObject.Code, cancellationToken).ConfigureAwait(false));

    private async Task<string> NextVersionNoAsync(Guid parentMaterialId, CancellationToken cancellationToken)
    {
        var existing = await repository.ExecuteInTransactionAsync(token => repository.GetVersionNosAsync(parentMaterialId, token), cancellationToken).ConfigureAwait(false);
        var taken = existing.ToHashSet(StringComparer.OrdinalIgnoreCase);
        for (var next = existing.Count + 1; ; next++)
        {
            var candidate = $"V{next}";
            if (!taken.Contains(candidate))
            {
                return candidate;
            }
        }
    }

    /// <summary>一行的值（不含 <c>id</c>）；字段清单里没有的预置列（被字段权限隐藏）不返回。</summary>
    private static Dictionary<string, JsonElement> LineValues(BomLine line, ObjectFieldSet lineFields)
    {
        var values = new Dictionary<string, JsonElement>(StringComparer.Ordinal);
        AddIfVisible(BomLineFields.LineNo, line.LineNo);
        AddIfVisible(BomLineFields.ChildMaterialId, line.ChildMaterialId);
        AddIfVisible(BomLineFields.Qty, Wire(line.Qty));
        AddIfVisible(BomLineFields.LossRate, Wire(line.LossRate));
        AddIfVisible(BomLineFields.IsKeyPart, line.IsKeyPart);
        AddIfVisible(BomLineFields.Remark, line.Remark);
        values[ExtensionValues.ValuesKey] = JsonSerializer.SerializeToElement(ExtensionValues.Visible(line.Ext, lineFields));
        return values;

        void AddIfVisible(string key, object? value)
        {
            if (lineFields.Fields.Any(field => field.Key == key))
            {
                values[key] = JsonSerializer.SerializeToElement(value);
            }
        }
    }

    private static Dictionary<string, IReadOnlyList<KeyValuePair<Guid, IReadOnlyDictionary<string, JsonElement>>>> PreviousLines(Bom bom, ObjectFieldSet lineFields) =>
        new(StringComparer.Ordinal)
        {
            [BomFields.Lines] =
            [
                .. bom.Lines.OrderBy(line => line.LineNo)
                    .Select(line => new KeyValuePair<Guid, IReadOnlyDictionary<string, JsonElement>>(line.Id, LineValues(line, lineFields))),
            ],
        };

    private static Dictionary<string, JsonElement> UnitAttrs(Unit unit) =>
        new Dictionary<string, JsonElement>(StringComparer.Ordinal)
        {
            ["scale"] = JsonSerializer.SerializeToElement(unit.Scale),
            ["roundingRule"] = JsonSerializer.SerializeToElement(QuantityRounding.ToWire(unit.Rounding)),
            ["uomName"] = JsonSerializer.SerializeToElement(unit.Name),
        };

    /// <summary>手工编码方式下新版本的编码：「基础编码-版本号」（规则见 <see cref="VersionedCodes"/>）。</summary>
    public static string VersionCode(string sourceCode, string sourceVersionNo, string versionNo) =>
        VersionedCodes.Compose(sourceCode, sourceVersionNo, versionNo, Bom.CodeMaxLength);

    /// <summary>候选项与显示用的物料名：「编码 名称」。</summary>
    public static string MaterialLabel(Material material)
    {
        ArgumentNullException.ThrowIfNull(material);
        return $"{material.Code} {material.Name}";
    }

    /// <summary>数量的接口表示：去掉多余尾零的十进制字符串（与 <see cref="QuantityRounding"/> 一致）。</summary>
    public static string Wire(decimal value) => (value / 1.0000000000000000000000000000m).ToString(CultureInfo.InvariantCulture);

    private static AppError CodeDuplicated(string code) =>
        new(CommonErrors.CodeDuplicated, new Dictionary<string, object?>(StringComparer.Ordinal) { ["code"] = code });

    private static AppError VersionDuplicated(string versionNo) =>
        AppError.Validation(FieldError.FromCode(BomFields.VersionNo, BomErrors.VersionDuplicated, new Dictionary<string, object?>(StringComparer.Ordinal) { ["versionNo"] = versionNo }));

    private static AppError ReferenceInvalid() =>
        AppError.Validation(FieldError.Validation(BomFields.ParentMaterialId, "validation.reference_invalid"));

    private sealed record BomFieldSets(ObjectFieldSet Header, ObjectFieldSet Line);

    private sealed class BomDetails(Guid parentId, IReadOnlyList<LineDraft> drafts, bool submitted)
    {
        public Guid ParentId { get; } = parentId;

        public IReadOnlyList<LineDraft> Drafts { get; } = drafts;

        public bool Submitted { get; } = submitted;

        public IReadOnlyList<PreparedLine> Prepared { get; set; } = [];
    }

    private sealed record PreparedLine(LineDraft Draft, decimal Qty);

    /// <summary>提交的一行（或既有的一行），尚未经业务校验。</summary>
    private sealed record LineDraft(int Index, Guid? Id, Guid ChildMaterialId, decimal Qty, decimal LossRate, bool IsKeyPart, string? Remark, JsonObject Ext)
    {
        public static LineDraft From(int index, BomLine line) =>
            new(index, line.Id, line.ChildMaterialId, line.Qty, line.LossRate, line.IsKeyPart, line.Remark, line.Ext);
    }

    /// <summary>新建版本时从来源 BOM 复制所需的内容（事务之外使用，不持有被跟踪的实体）。</summary>
    private sealed record Snapshot(Guid Id, string Code, string VersionNo, Guid ParentMaterialId, string Status, string? Remark, JsonObject Ext, IReadOnlyList<SnapshotLine> Lines)
    {
        public static Snapshot From(Bom bom) =>
            new(bom.Id, bom.Code, bom.VersionNo, bom.ParentMaterialId, bom.Status, bom.Remark, (JsonObject)bom.Ext.DeepClone(),
                [.. bom.Lines.OrderBy(line => line.LineNo).Select(line => new SnapshotLine(line.ChildMaterialId, line.Qty, line.LossRate, line.IsKeyPart, line.Remark, (JsonObject)line.Ext.DeepClone()))]);
    }

    private sealed record SnapshotLine(Guid ChildMaterialId, decimal Qty, decimal LossRate, bool IsKeyPart, string? Remark, JsonObject Ext);
}
