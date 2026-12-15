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
using Platform.Kernel.Schemas;
using Platform.Kernel.Workflow;

using FieldError = BuildingBlocks.Errors.FieldError;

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
    INumberingService numbering,
    IBusinessObjectRegistry registry,
    IObjectFieldProvider fieldProvider,
    IFieldAccessProvider fieldAccess,
    IFormLayoutProvider formLayouts,
    IEnumerable<IReferenceDisplayResolver> referenceResolvers,
    IDynamicListService listService,
    IStateMachineService stateMachine,
    IApprovalService approval,
    ITenantContext tenantContext,
    TimeProvider timeProvider)
{
    /// <summary>多级展开的层级上限（含）；默认 10 层。</summary>
    public const int MaxLevels = 20;

    public const int DefaultLevels = 10;

    public async Task<Result<RecordData>> GetAsync(Guid id, CancellationToken cancellationToken)
    {
        if (!tenantContext.IsResolved)
        {
            return AuthErrors.SessionExpired;
        }

        var fields = await GetFieldsAsync(cancellationToken).ConfigureAwait(false);
        return await repository.ExecuteInTransactionAsync<Result<RecordData>>(
            async token =>
            {
                var bom = await repository.FindAsync(id, token).ConfigureAwait(false);
                return bom is null ? AppError.NotFound() : await ToRecordAsync(bom, fields, token).ConfigureAwait(false);
            },
            cancellationToken).ConfigureAwait(false);
    }

    /// <summary>列表查询：只针对表头（契约 §4.4），筛选、排序、分页交给内核动态列表。</summary>
    public Task<Result<ListQueryResponse>> QueryAsync(ListQueryRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        return listService.QueryAsync(BomObject.Code, request, cancellationToken);
    }

    /// <summary>当前用户在该 BOM 当前状态下可执行的动作（详情页按钮据此显示，FE-201）。</summary>
    public async Task<Result<IReadOnlyList<AvailableAction>>> GetActionsAsync(Guid id, CancellationToken cancellationToken)
    {
        if (!tenantContext.IsResolved)
        {
            return AuthErrors.SessionExpired;
        }

        var status = await repository.ExecuteInTransactionAsync(async token => (await repository.FindAsync(id, token).ConfigureAwait(false))?.Status, cancellationToken).ConfigureAwait(false);
        return status is null ? AppError.NotFound() : await stateMachine.GetAvailableActionsAsync(BomObject.Code, status, cancellationToken).ConfigureAwait(false);
    }

    public async Task<Result<RecordData>> CreateAsync(SaveRecordRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (RequireUser() is { } unauthorized)
        {
            return unauthorized;
        }

        var fields = await GetFieldsAsync(cancellationToken).ConfigureAwait(false);
        var input = ReadHeader(request, out var invalid);
        if (invalid is not null)
        {
            return invalid;
        }

        var mode = await numbering.GetModeAsync(BomObject.Code, cancellationToken).ConfigureAwait(false);
        if (mode.IsFailure)
        {
            return mode.Error;
        }

        var schema = await BuildSchemaAsync(FormMode.Create, cancellationToken).ConfigureAwait(false);
        var validated = FormSubmission.Validate(schema, request.Values);
        if (validated.IsFailure)
        {
            var error = validated.Error;
            if (mode.Value == NumberingMode.Manual && string.IsNullOrWhiteSpace(input.Code) && error.Code == CommonErrors.ValidationFailed)
            {
                return AppError.Validation([FieldError.Validation(BomFields.Code, "validation.required"), .. error.FieldErrors]);
            }

            return error;
        }

        var headerExt = request.Values.TryGetValue(ExtensionValues.ValuesKey, out var submittedExt)
            ? ExtensionValues.Merge([], submittedExt, fields.Header)
            : Result.Ok(new JsonObject());
        if (headerExt.IsFailure)
        {
            return headerExt.Error;
        }

        var extReferences = await ReferenceExistence.CheckAsync(referenceResolvers, fields.Header, headerExt.Value, null, cancellationToken).ConfigureAwait(false);
        if (extReferences.IsFailure)
        {
            return extReferences.Error;
        }

        var drafts = await ReadLinesAsync(request.Values, new Dictionary<Guid, BomLine>(), fields.Line, cancellationToken).ConfigureAwait(false);
        if (drafts.IsFailure)
        {
            return drafts.Error;
        }

        var parentId = input.ParentMaterialId ?? Guid.Empty;
        var prepared = await repository.ExecuteInTransactionAsync(token => PrepareAsync(parentId, drafts.Value, token), cancellationToken).ConfigureAwait(false);
        if (prepared.IsFailure)
        {
            return prepared.Error;
        }

        var now = timeProvider.GetUtcNow();
        var userId = tenantContext.UserId!.Value; // RequireUser 已确认

        var versionNo = string.IsNullOrWhiteSpace(input.VersionNo)
            ? await NextVersionNoAsync(parentId, cancellationToken).ConfigureAwait(false)
            : input.VersionNo;

        var code = input.Code;
        if (mode.Value != NumberingMode.Manual)
        {
            var dryRun = Bom.Create("-", input.ParentMaterialId, versionNo, input.EffectiveDate, input.Remark, headerExt.Value, null, now, userId);
            if (dryRun.IsFailure)
            {
                return dryRun.Error;
            }

            var resolved = await numbering.ResolveCodeAsync(BomObject.Code, input.Code, null, cancellationToken).ConfigureAwait(false);
            if (resolved.IsFailure)
            {
                return resolved.Error;
            }

            code = resolved.Value;
        }

        var created = Bom.Create(code, input.ParentMaterialId, versionNo, input.EffectiveDate, input.Remark, headerExt.Value, null, now, userId);
        if (created.IsFailure)
        {
            return created.Error;
        }

        var bom = created.Value;
        AddLines(bom, prepared.Value);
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
    /// 修改（整单提交）：只有草稿可改，其余返回 <see cref="BomErrors.VersionLocked"/>。未提交的表头字段保持原值；明细 <c>lines</c> 未提交视为未修改，
    /// 提交了就按 <c>id</c> 对比（新增 / 修改 / 删除），行号按提交顺序重排。
    /// </summary>
    public async Task<Result<RecordData>> UpdateAsync(Guid id, SaveRecordRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (RequireUser() is { } unauthorized)
        {
            return unauthorized;
        }

        var fields = await GetFieldsAsync(cancellationToken).ConfigureAwait(false);
        var schema = await BuildSchemaAsync(FormMode.Edit, cancellationToken).ConfigureAwait(false);
        var input = ReadHeader(request, out var invalid);
        if (invalid is not null)
        {
            return invalid;
        }

        try
        {
            return await repository.ExecuteInTransactionAsync<Result<RecordData>>(
                async token =>
                {
                    if (await repository.FindAsync(id, token).ConfigureAwait(false) is not { } bom)
                    {
                        return AppError.NotFound();
                    }

                    if (request.Version is not { } version)
                    {
                        return AppError.Validation(FieldError.Validation("version", "validation.required"));
                    }

                    if (bom.Status != BomStatuses.Draft)
                    {
                        return new AppError(BomErrors.VersionLocked);
                    }

                    var current = await ToRecordAsync(bom, fields, token).ConfigureAwait(false);
                    var validated = FormSubmission.Validate(schema, request.Values, current.Values, PreviousLines(bom, fields.Line));
                    if (validated.IsFailure)
                    {
                        return validated.Error;
                    }

                    var headerExt = request.Values.TryGetValue(ExtensionValues.ValuesKey, out var submittedExt)
                        ? ExtensionValues.Merge(bom.Ext, submittedExt, fields.Header)
                        : Result.Ok(bom.Ext);
                    if (headerExt.IsFailure)
                    {
                        return headerExt.Error;
                    }

                    var extReferences = await ReferenceExistence.CheckAsync(referenceResolvers, fields.Header, headerExt.Value, bom.Ext, token).ConfigureAwait(false);
                    if (extReferences.IsFailure)
                    {
                        return extReferences.Error;
                    }

                    var has = request.Values;
                    var parentId = has.ContainsKey(BomFields.ParentMaterialId) ? input.ParentMaterialId : bom.ParentMaterialId;
                    var versionNo = has.ContainsKey(BomFields.VersionNo) ? input.VersionNo : bom.VersionNo;

                    var existing = bom.Lines.ToDictionary(line => line.Id);
                    var linesSubmitted = has.TryGetValue(BomFields.Lines, out var lines) && lines.ValueKind != JsonValueKind.Null;
                    var drafts = linesSubmitted
                        ? await ReadLinesAsync(has, existing, fields.Line, token).ConfigureAwait(false)
                        : Result.Ok<IReadOnlyList<LineDraft>>([.. bom.Lines.Select((line, index) => LineDraft.From(index, line))]);
                    if (drafts.IsFailure)
                    {
                        return drafts.Error;
                    }

                    var prepared = await PrepareAsync(parentId ?? Guid.Empty, drafts.Value, token).ConfigureAwait(false);
                    if (prepared.IsFailure)
                    {
                        return prepared.Error;
                    }

                    if (versionNo is not null
                        && await repository.VersionExistsAsync(parentId!.Value, versionNo.Trim(), bom.Id, token).ConfigureAwait(false))
                    {
                        return VersionDuplicated(versionNo);
                    }

                    var now = timeProvider.GetUtcNow();
                    var userId = tenantContext.UserId!.Value; // RequireUser 已确认
                    var updated = bom.Update(
                        parentId,
                        versionNo,
                        has.ContainsKey(BomFields.EffectiveDate) ? input.EffectiveDate : bom.EffectiveDate,
                        has.ContainsKey(BomFields.Remark) ? input.Remark : bom.Remark,
                        headerExt.Value,
                        now,
                        userId);
                    if (updated.IsFailure)
                    {
                        return updated.Error;
                    }

                    if (linesSubmitted)
                    {
                        ApplyLines(bom, prepared.Value, existing);
                    }

                    repository.ExpectVersion(bom, version);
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
        catch (BomVersionDuplicatedException)
        {
            return CommonErrors.CodeDuplicated;
        }
        catch (BomRelationViolatedException)
        {
            return ReferenceInvalid();
        }
    }

    /// <summary>删除：只有草稿可删（连同明细）；其余状态走失效，留下历史。</summary>
    public async Task<Result> DeleteAsync(Guid id, CancellationToken cancellationToken)
    {
        if (RequireUser() is { } unauthorized)
        {
            return unauthorized;
        }

        try
        {
            return await repository.ExecuteInTransactionAsync<Result>(
                async token =>
                {
                    if (await repository.FindAsync(id, token).ConfigureAwait(false) is not { } bom)
                    {
                        return AppError.NotFound();
                    }

                    if (bom.Status != BomStatuses.Draft)
                    {
                        return new AppError(BomErrors.NotDeletable);
                    }

                    repository.Remove(bom);
                    await repository.SaveChangesAsync(token).ConfigureAwait(false);
                    return Result.Ok();
                },
                result => result.IsSuccess,
                cancellationToken).ConfigureAwait(false);
        }
        catch (ConcurrencyConflictException)
        {
            return AppError.NotFound();
        }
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

                    var now = timeProvider.GetUtcNow();
                    var userId = tenantContext.UserId!.Value;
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

                    bom.SetStatus(fired.Value.To, timeProvider.GetUtcNow(), tenantContext.UserId!.Value);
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

        var mode = await numbering.GetModeAsync(BomObject.Code, cancellationToken).ConfigureAwait(false);
        if (mode.IsFailure)
        {
            return mode.Error;
        }

        // 手工编码方式没有可复制的编码：新版本沿用「原编码-版本号」避免与原件冲突（用户可在草稿期间之外不再改编码，故按规则自动生成时才由规则决定）
        var requested = mode.Value == NumberingMode.Manual ? VersionCode(source.Code, source.VersionNo, versionNo) : null;
        var now = timeProvider.GetUtcNow();
        var userId = tenantContext.UserId!.Value;
        var resolved = await numbering.ResolveCodeAsync(BomObject.Code, requested, null, cancellationToken).ConfigureAwait(false);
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
                        bom.SetStatus(fired.Value.To, timeProvider.GetUtcNow(), tenantContext.UserId ?? bom.UpdatedBy);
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
        if (!tenantContext.IsResolved)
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

        var fields = await GetFieldsAsync(cancellationToken).ConfigureAwait(false);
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
        if (!tenantContext.IsResolved)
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

        var fields = await GetFieldsAsync(cancellationToken).ConfigureAwait(false);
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
        var now = timeProvider.GetUtcNow();
        var userId = tenantContext.UserId ?? bom.UpdatedBy;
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
        await repository.LockStructureAsync(tenantContext.TenantId!.Value, cancellationToken).ConfigureAwait(false);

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

    private static void AddLines(Bom bom, IReadOnlyList<PreparedLine> prepared)
    {
        var created = new List<BomLine>(prepared.Count);
        foreach (var line in prepared)
        {
            var entity = BomLine.Create(line.Draft.ChildMaterialId, line.Qty, line.Draft.LossRate, line.Draft.IsKeyPart, line.Draft.Remark, line.Draft.Ext);
            bom.AddLine(entity);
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

            var extReferences = await ReferenceExistence.CheckAsync(referenceResolvers, lineFields, ext.Value, original?.Ext, cancellationToken).ConfigureAwait(false);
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

    /// <summary>表头预置字段：文本为字符串或 <c>null</c>，引用为 UUID 字符串或 <c>null</c>，日期为 <c>yyyy-MM-dd</c>。类型不符返回请求无效。</summary>
    private static HeaderInput ReadHeader(SaveRecordRequest request, out AppError? invalid)
    {
        AppError? problem = null;
        var input = new HeaderInput(
            Text(BomFields.Code),
            Text(BomFields.ParentMaterialId) is { } parent && Guid.TryParse(parent, out var parentId) ? parentId : null,
            Text(BomFields.VersionNo),
            Text(BomFields.EffectiveDate) is { } date && DateOnly.TryParseExact(date, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var effective) ? effective : null,
            Text(BomFields.Remark));
        invalid = problem;
        return input;

        string? Text(string key)
        {
            if (!request.Values.TryGetValue(key, out var value) || value.ValueKind == JsonValueKind.Null)
            {
                return null;
            }

            if (value.ValueKind == JsonValueKind.String)
            {
                return value.GetString();
            }

            problem ??= new AppError(CommonErrors.RequestInvalid, detail: $"{key} 必须是字符串");
            return null;
        }
    }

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

    private async Task<RecordData> ToRecordAsync(Bom bom, BomFieldSets fields, CancellationToken cancellationToken)
    {
        var ids = bom.Lines.Select(line => line.ChildMaterialId).Append(bom.ParentMaterialId).Distinct().ToList();
        var materials = await repository.FindMaterialsAsync(ids, cancellationToken).ConfigureAwait(false);
        var units = await repository.FindUnitsAsync([.. materials.Values.Select(material => material.UomId).Distinct()], cancellationToken).ConfigureAwait(false);

        var values = new Dictionary<string, JsonElement>(StringComparer.Ordinal);
        AddIfVisible(BomFields.Code, bom.Code);
        AddIfVisible(BomFields.ParentMaterialId, bom.ParentMaterialId);
        AddIfVisible(BomFields.VersionNo, bom.VersionNo);
        AddIfVisible(BomFields.EffectiveDate, bom.EffectiveDate?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
        AddIfVisible(BomFields.Status, bom.Status);
        AddIfVisible(BomFields.Remark, bom.Remark);
        values[ExtensionValues.ValuesKey] = JsonSerializer.SerializeToElement(ExtensionValues.Visible(bom.Ext, fields.Header));

        var rows = new List<Dictionary<string, JsonElement>>();
        var rowDisplay = new Dictionary<string, IReadOnlyDictionary<string, JsonElement>>(StringComparer.Ordinal);
        var rowAttrs = new Dictionary<string, IReadOnlyDictionary<string, IReadOnlyDictionary<string, JsonElement>>>(StringComparer.Ordinal);
        foreach (var line in bom.Lines.OrderBy(line => line.LineNo))
        {
            var row = LineValues(line, fields.Line);
            row["id"] = JsonSerializer.SerializeToElement(line.Id);
            rows.Add(row);

            var key = line.Id.ToString("D");
            var labels = new Dictionary<string, JsonElement>(StringComparer.Ordinal);
            foreach (var (extKey, name) in await ReferenceExistence.DisplayAsync(referenceResolvers, fields.Line, line.Ext, cancellationToken).ConfigureAwait(false))
            {
                labels[extKey] = name;
            }

            if (materials.TryGetValue(line.ChildMaterialId, out var child) && fields.Line.Fields.Any(field => field.Key == BomLineFields.ChildMaterialId))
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

        values[BomFields.Lines] = JsonSerializer.SerializeToElement(rows);

        var display = new Dictionary<string, JsonElement>(StringComparer.Ordinal);
        if (materials.TryGetValue(bom.ParentMaterialId, out var parent) && fields.Header.Fields.Any(field => field.Key == BomFields.ParentMaterialId))
        {
            display[BomFields.ParentMaterialId] = JsonSerializer.SerializeToElement(MaterialLabel(parent));
        }

        foreach (var (key, name) in await ReferenceExistence.DisplayAsync(referenceResolvers, fields.Header, bom.Ext, cancellationToken).ConfigureAwait(false))
        {
            display[key] = name;
        }

        return new RecordData
        {
            Id = bom.Id,
            Version = bom.Version,
            Values = values,
            Display = display.Count == 0 ? null : display,
            DetailDisplay = rowDisplay.Count == 0
                ? null
                : new Dictionary<string, IReadOnlyDictionary<string, IReadOnlyDictionary<string, JsonElement>>>(StringComparer.Ordinal) { [BomFields.Lines] = rowDisplay },
            DetailAttrs = rowAttrs.Count == 0
                ? null
                : new Dictionary<string, IReadOnlyDictionary<string, IReadOnlyDictionary<string, IReadOnlyDictionary<string, JsonElement>>>>(StringComparer.Ordinal) { [BomFields.Lines] = rowAttrs },
        };

        void AddIfVisible(string key, object? value)
        {
            if (fields.Header.Fields.Any(field => field.Key == key))
            {
                values[key] = JsonSerializer.SerializeToElement(value);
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

    /// <summary>
    /// 手工编码方式下新版本的编码：「基础编码-版本号」。来源编码若已以「-来源版本号」结尾先去掉，避免逐版本越拼越长；
    /// 超过编码长度上限时截短基础编码（版本号唯一，所以编码仍是唯一的）。
    /// </summary>
    public static string VersionCode(string sourceCode, string sourceVersionNo, string versionNo)
    {
        ArgumentNullException.ThrowIfNull(sourceCode);
        ArgumentNullException.ThrowIfNull(sourceVersionNo);
        ArgumentNullException.ThrowIfNull(versionNo);

        var suffix = "-" + versionNo;
        var previous = "-" + sourceVersionNo;
        var baseCode = sourceCode.Length > previous.Length && sourceCode.EndsWith(previous, StringComparison.Ordinal)
            ? sourceCode[..^previous.Length]
            : sourceCode;
        var room = Bom.CodeMaxLength - suffix.Length;
        if (baseCode.Length > room)
        {
            baseCode = baseCode[..Math.Max(room, 0)];
            if (baseCode.Length > 0 && char.IsHighSurrogate(baseCode[^1]))
            {
                baseCode = baseCode[..^1];
            }
        }

        return baseCode + suffix;
    }

    /// <summary>候选项与显示用的物料名：「编码 名称」。</summary>
    public static string MaterialLabel(Material material)
    {
        ArgumentNullException.ThrowIfNull(material);
        return $"{material.Code} {material.Name}";
    }

    /// <summary>数量的接口表示：去掉多余尾零的十进制字符串（与 <see cref="QuantityRounding"/> 一致）。</summary>
    public static string Wire(decimal value) => (value / 1.0000000000000000000000000000m).ToString(CultureInfo.InvariantCulture);

    /// <summary>表头与明细行的字段清单，已按当前用户的字段权限处理（F-K07）。</summary>
    private async Task<BomFieldSets> GetFieldsAsync(CancellationToken cancellationToken)
    {
        var header = await GetObjectFieldsAsync(BomObject.Code, cancellationToken).ConfigureAwait(false);
        var line = await GetObjectFieldsAsync(BomLineObject.Code, cancellationToken).ConfigureAwait(false);
        return new BomFieldSets(header, line);
    }

    private async Task<ObjectFieldSet> GetObjectFieldsAsync(string objectCode, CancellationToken cancellationToken)
    {
        var fields = await fieldProvider.GetAsync(objectCode, cancellationToken).ConfigureAwait(false)
            ?? throw new InvalidOperationException($"业务对象 {objectCode} 未登记到元数据内核。");
        return fields.Apply(await fieldAccess.GetAsync(objectCode, cancellationToken).ConfigureAwait(false));
    }

    private async Task<FormSchema> BuildSchemaAsync(FormMode mode, CancellationToken cancellationToken) =>
        await ObjectFormSchema.BuildAsync(BomObject.Code, mode, registry, fieldProvider, fieldAccess, formLayouts, cancellationToken).ConfigureAwait(false)
            ?? throw new InvalidOperationException($"业务对象 {BomObject.Code} 未登记到元数据内核。");

    private AppError? RequireUser() =>
        tenantContext.IsResolved && tenantContext.UserId is not null ? null : new AppError(AuthErrors.SessionExpired);

    private static AppError CodeDuplicated(string code) =>
        new(CommonErrors.CodeDuplicated, new Dictionary<string, object?>(StringComparer.Ordinal) { ["code"] = code });

    private static AppError VersionDuplicated(string versionNo) =>
        AppError.Validation(FieldError.FromCode(BomFields.VersionNo, BomErrors.VersionDuplicated, new Dictionary<string, object?>(StringComparer.Ordinal) { ["versionNo"] = versionNo }));

    private static AppError ReferenceInvalid() =>
        AppError.Validation(FieldError.Validation(BomFields.ParentMaterialId, "validation.reference_invalid"));

    private sealed record HeaderInput(string? Code, Guid? ParentMaterialId, string? VersionNo, DateOnly? EffectiveDate, string? Remark);

    private sealed record BomFieldSets(ObjectFieldSet Header, ObjectFieldSet Line);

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
