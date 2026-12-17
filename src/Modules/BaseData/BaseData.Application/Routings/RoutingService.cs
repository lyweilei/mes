using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using BaseData.Contracts.Routings;
using BaseData.Domain.Materials;
using BaseData.Domain.Processes;
using BaseData.Domain.Routings;
using BuildingBlocks.Concurrency;
using BuildingBlocks.Errors;
using Platform.Kernel.Approval;
using Platform.Kernel.Errors;
using Platform.Kernel.Forms;
using Platform.Kernel.Formulas;
using Platform.Kernel.Lists;
using Platform.Kernel.Metadata;
using Platform.Kernel.MultiTenancy;
using Platform.Kernel.Numbering;
using Platform.Kernel.Permissions;
using Platform.Kernel.Quantities;
using Platform.Kernel.Schemas;
using Platform.Kernel.Workflow;

using FieldError = BuildingBlocks.Errors.FieldError;

namespace BaseData.Application.Routings;

/// <summary>
/// 工艺路线用例（F-B05，BE-210）：表头 + 适用物料 + 工序行的整单保存（契约 §4.4、ADR 0057 / 0058 / 0063）。
/// 保存前按表单 Schema（表头与两张子表，内核 <see cref="FormSubmission"/>）校验，再做业务校验：适用物料、工序须存在且启用，
/// 加工类型缺省带出工序的加工类型，标准工时用内核公式引擎（<see cref="IFormulaEngine"/>）按 <see cref="RoutingFormulas.StandardHours"/> 求值。
/// 状态走内核状态机（草稿 → 审核中 → 已生效 → 已失效），生效走审批（租户开关，F-K13）；新版生效时，同一版本链的旧版自动失效，
/// 适用物料若已在其他路线的生效版本里则不能生效（F-B05 规则 2）。一个命令一个事务；列表查询走内核动态列表。
/// </summary>
public sealed class RoutingService(
    IRoutingRepository repository,
    INumberingService numbering,
    IBusinessObjectRegistry registry,
    IObjectFieldProvider fieldProvider,
    IFieldAccessProvider fieldAccess,
    IFormLayoutProvider formLayouts,
    IEnumerable<IReferenceDisplayResolver> referenceResolvers,
    IDynamicListService listService,
    IStateMachineService stateMachine,
    IApprovalService approval,
    IFormulaEngine formulaEngine,
    ITenantContext tenantContext,
    TimeProvider timeProvider)
{
    /// <summary>标准工时公式可引用的字段（键与 <see cref="RoutingStepFields"/> 一致）。</summary>
    private static readonly FormulaSchema _standardHoursSchema = new(
    [
        KeyValuePair.Create(RoutingStepFields.SetupHours, FormulaType.Number),
        KeyValuePair.Create(RoutingStepFields.UnitHours, FormulaType.Number),
        KeyValuePair.Create(RoutingStepFields.StandardBatch, FormulaType.Number),
    ]);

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
                var routing = await repository.FindAsync(id, token).ConfigureAwait(false);
                return routing is null ? AppError.NotFound() : await ToRecordAsync(routing, fields, token).ConfigureAwait(false);
            },
            cancellationToken).ConfigureAwait(false);
    }

    /// <summary>同一版本链的全部版本（新版本在前）；任一版本的 ID 都可以作入口，不存在或属于其他租户返回 404（F-B05 版本列表）。</summary>
    public async Task<Result<IReadOnlyList<RecordData>>> GetVersionsAsync(Guid id, CancellationToken cancellationToken)
    {
        if (!tenantContext.IsResolved)
        {
            return AuthErrors.SessionExpired;
        }

        var fields = await GetFieldsAsync(cancellationToken).ConfigureAwait(false);
        return await repository.ExecuteInTransactionAsync<Result<IReadOnlyList<RecordData>>>(
            async token =>
            {
                if (await repository.FindAsync(id, token).ConfigureAwait(false) is not { } routing)
                {
                    return AppError.NotFound();
                }

                var versions = await repository.FindByLineageAsync(routing.LineageId, token).ConfigureAwait(false);
                var records = new List<RecordData>(versions.Count);
                foreach (var version in versions)
                {
                    records.Add(await ToRecordAsync(version, fields, token).ConfigureAwait(false));
                }

                return records;
            },
            cancellationToken).ConfigureAwait(false);
    }

    /// <summary>某物料当前生效的工艺路线（F-B05 规则 2：同一物料同一时间只有一个）；物料不存在或没有生效路线时返回 404。</summary>
    public async Task<Result<RecordData>> GetActiveByMaterialAsync(Guid materialId, CancellationToken cancellationToken)
    {
        if (!tenantContext.IsResolved)
        {
            return AuthErrors.SessionExpired;
        }

        var fields = await GetFieldsAsync(cancellationToken).ConfigureAwait(false);
        return await repository.ExecuteInTransactionAsync<Result<RecordData>>(
            async token =>
            {
                if (!(await repository.FindMaterialsAsync([materialId], token).ConfigureAwait(false)).ContainsKey(materialId))
                {
                    return AppError.NotFound();
                }

                if (await repository.FindActiveIdByMaterialAsync(materialId, token).ConfigureAwait(false) is not { } routingId
                    || await repository.FindAsync(routingId, token).ConfigureAwait(false) is not { } routing)
                {
                    return AppError.NotFound();
                }

                return await ToRecordAsync(routing, fields, token).ConfigureAwait(false);
            },
            cancellationToken).ConfigureAwait(false);
    }

    /// <summary>列表查询：只针对表头（契约 §4.4），筛选、排序、分页交给内核动态列表。</summary>
    public Task<Result<ListQueryResponse>> QueryAsync(ListQueryRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        return listService.QueryAsync(RoutingObject.Code, request, cancellationToken);
    }

    /// <summary>当前用户在该工艺路线当前状态下可执行的动作（详情页按钮据此显示，FE-201）。</summary>
    /// <summary>
    /// 当前用户在指定状态下可执行的动作（列表页按行状态取，不依赖具体记录；状态未知返回空列表）。
    /// </summary>
    public async Task<Result<IReadOnlyList<AvailableAction>>> GetActionsByStatusAsync(string? status, CancellationToken cancellationToken)
    {
        if (!tenantContext.IsResolved)
        {
            return AuthErrors.SessionExpired;
        }

        if (string.IsNullOrWhiteSpace(status))
        {
            return AppError.Validation(FieldError.Validation("status", "validation.required"));
        }

        return await stateMachine.GetAvailableActionsAsync(RoutingObject.Code, status, cancellationToken).ConfigureAwait(false);
    }

    public async Task<Result<IReadOnlyList<AvailableAction>>> GetActionsAsync(Guid id, CancellationToken cancellationToken)
    {
        if (!tenantContext.IsResolved)
        {
            return AuthErrors.SessionExpired;
        }

        var status = await repository.ExecuteInTransactionAsync(async token => (await repository.FindAsync(id, token).ConfigureAwait(false))?.Status, cancellationToken).ConfigureAwait(false);
        return status is null ? AppError.NotFound() : await stateMachine.GetAvailableActionsAsync(RoutingObject.Code, status, cancellationToken).ConfigureAwait(false);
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

        var mode = await numbering.GetModeAsync(RoutingObject.Code, cancellationToken).ConfigureAwait(false);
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
                return AppError.Validation([FieldError.Validation(RoutingFields.Code, "validation.required"), .. error.FieldErrors]);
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

        var materialDrafts = await ReadMaterialsAsync(request.Values, new Dictionary<Guid, RoutingMaterial>(), fields.Material, cancellationToken).ConfigureAwait(false);
        if (materialDrafts.IsFailure)
        {
            return materialDrafts.Error;
        }

        var stepDrafts = await ReadStepsAsync(request.Values, new Dictionary<Guid, RoutingStep>(), fields.Step, cancellationToken).ConfigureAwait(false);
        if (stepDrafts.IsFailure)
        {
            return stepDrafts.Error;
        }

        var prepared = await repository.ExecuteInTransactionAsync(token => PrepareAsync(materialDrafts.Value, stepDrafts.Value, token), cancellationToken).ConfigureAwait(false);
        if (prepared.IsFailure)
        {
            return prepared.Error;
        }

        var now = timeProvider.GetUtcNow();
        var userId = tenantContext.UserId!.Value; // RequireUser 已确认
        var versionNo = string.IsNullOrWhiteSpace(input.VersionNo) ? "V1" : input.VersionNo;

        var code = input.Code;
        if (mode.Value != NumberingMode.Manual)
        {
            var dryRun = Routing.Create("-", input.Name, versionNo, input.EffectiveDate, input.Remark, headerExt.Value, null, null, now, userId);
            if (dryRun.IsFailure)
            {
                return dryRun.Error;
            }

            var resolved = await numbering.ResolveCodeAsync(RoutingObject.Code, input.Code, null, cancellationToken).ConfigureAwait(false);
            if (resolved.IsFailure)
            {
                return resolved.Error;
            }

            code = resolved.Value;
        }

        var created = Routing.Create(code, input.Name, versionNo, input.EffectiveDate, input.Remark, headerExt.Value, null, null, now, userId);
        if (created.IsFailure)
        {
            return created.Error;
        }

        var routing = created.Value;
        AddChildren(routing, prepared.Value);
        try
        {
            var conflict = await repository.ExecuteInTransactionAsync<AppError?>(token => SaveNewAsync(routing, token), cancellationToken).ConfigureAwait(false);
            if (conflict is not null)
            {
                return conflict;
            }
        }
        catch (RoutingCodeDuplicatedException)
        {
            return CodeDuplicated(routing.Code);
        }
        catch (RoutingVersionDuplicatedException)
        {
            return VersionDuplicated(routing.VersionNo);
        }
        catch (RoutingRelationViolatedException)
        {
            return ReferenceInvalid();
        }

        return await repository.ExecuteInTransactionAsync<Result<RecordData>>(
            async token => await ToRecordAsync(routing, fields, token).ConfigureAwait(false),
            cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// 修改（整单提交）：只有草稿可改，其余返回 <see cref="RoutingErrors.VersionLocked"/>。未提交的表头字段保持原值；子表 <c>materials</c> / <c>steps</c> 未提交视为未修改，
    /// 提交了就按 <c>id</c> 对比（新增 / 修改 / 删除），工序行的顺序号按提交顺序重排。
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

        var versionNoForConflict = input.VersionNo ?? string.Empty;
        try
        {
            return await repository.ExecuteInTransactionAsync<Result<RecordData>>(
                async token =>
                {
                    if (await repository.FindAsync(id, token).ConfigureAwait(false) is not { } routing)
                    {
                        return AppError.NotFound();
                    }

                    if (request.Version is not { } version)
                    {
                        return AppError.Validation(FieldError.Validation("version", "validation.required"));
                    }

                    if (routing.Status != RoutingStatuses.Draft)
                    {
                        return new AppError(RoutingErrors.VersionLocked);
                    }

                    var current = await ToRecordAsync(routing, fields, token).ConfigureAwait(false);
                    var validated = FormSubmission.Validate(schema, request.Values, current.Values, PreviousRows(routing, fields));
                    if (validated.IsFailure)
                    {
                        return validated.Error;
                    }

                    var headerExt = request.Values.TryGetValue(ExtensionValues.ValuesKey, out var submittedExt)
                        ? ExtensionValues.Merge(routing.Ext, submittedExt, fields.Header)
                        : Result.Ok(routing.Ext);
                    if (headerExt.IsFailure)
                    {
                        return headerExt.Error;
                    }

                    var extReferences = await ReferenceExistence.CheckAsync(referenceResolvers, fields.Header, headerExt.Value, routing.Ext, token).ConfigureAwait(false);
                    if (extReferences.IsFailure)
                    {
                        return extReferences.Error;
                    }

                    var has = request.Values;
                    var name = has.ContainsKey(RoutingFields.Name) ? input.Name : routing.Name;
                    var versionNo = has.ContainsKey(RoutingFields.VersionNo) ? input.VersionNo : routing.VersionNo;

                    var existingMaterials = routing.Materials.ToDictionary(row => row.Id);
                    var materialsSubmitted = has.TryGetValue(RoutingFields.Materials, out var materialRows) && materialRows.ValueKind != JsonValueKind.Null;
                    var materialDrafts = materialsSubmitted
                        ? await ReadMaterialsAsync(has, existingMaterials, fields.Material, token).ConfigureAwait(false)
                        : Result.Ok<IReadOnlyList<MaterialDraft>>([.. routing.Materials.OrderBy(row => row.Id).Select((row, index) => MaterialDraft.From(index, row))]);
                    if (materialDrafts.IsFailure)
                    {
                        return materialDrafts.Error;
                    }

                    var existingSteps = routing.Steps.ToDictionary(step => step.Id);
                    var stepsSubmitted = has.TryGetValue(RoutingFields.Steps, out var stepRows) && stepRows.ValueKind != JsonValueKind.Null;
                    var stepDrafts = stepsSubmitted
                        ? await ReadStepsAsync(has, existingSteps, fields.Step, token).ConfigureAwait(false)
                        : Result.Ok<IReadOnlyList<StepDraft>>([.. routing.Steps.Select((step, index) => StepDraft.From(index, step))]);
                    if (stepDrafts.IsFailure)
                    {
                        return stepDrafts.Error;
                    }

                    var prepared = await PrepareAsync(materialDrafts.Value, stepDrafts.Value, token).ConfigureAwait(false);
                    if (prepared.IsFailure)
                    {
                        return prepared.Error;
                    }

                    if (versionNo is not null
                        && await repository.VersionExistsAsync(routing.LineageId, versionNo.Trim(), routing.Id, token).ConfigureAwait(false))
                    {
                        return VersionDuplicated(versionNo);
                    }

                    var now = timeProvider.GetUtcNow();
                    var userId = tenantContext.UserId!.Value; // RequireUser 已确认
                    var updated = routing.Update(
                        name,
                        versionNo,
                        has.ContainsKey(RoutingFields.EffectiveDate) ? input.EffectiveDate : routing.EffectiveDate,
                        has.ContainsKey(RoutingFields.Remark) ? input.Remark : routing.Remark,
                        headerExt.Value,
                        now,
                        userId);
                    if (updated.IsFailure)
                    {
                        return updated.Error;
                    }

                    if (materialsSubmitted)
                    {
                        ApplyMaterials(routing, prepared.Value.Materials, existingMaterials);
                    }

                    if (stepsSubmitted)
                    {
                        ApplySteps(routing, prepared.Value.Steps, existingSteps);
                    }

                    repository.ExpectVersion(routing, version);
                    await repository.SaveChangesAsync(token).ConfigureAwait(false);
                    return await ToRecordAsync(routing, fields, token).ConfigureAwait(false);
                },
                result => result.IsSuccess,
                cancellationToken).ConfigureAwait(false);
        }
        catch (ConcurrencyConflictException)
        {
            return CommonErrors.ConcurrencyConflict;
        }
        catch (RoutingVersionDuplicatedException)
        {
            return VersionDuplicated(versionNoForConflict);
        }
        catch (RoutingRelationViolatedException)
        {
            return ReferenceInvalid();
        }
    }

    /// <summary>删除：只有草稿可删（连同子表行）；其余状态走失效，留下历史。</summary>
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
                    if (await repository.FindAsync(id, token).ConfigureAwait(false) is not { } routing)
                    {
                        return AppError.NotFound();
                    }

                    if (routing.Status != RoutingStatuses.Draft)
                    {
                        return new AppError(RoutingErrors.NotDeletable);
                    }

                    repository.Remove(routing);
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
    /// 提交审核：重新校验（物料、工序状态可能已变化；适用物料是否已在别的生效路线里）→ 草稿 → 审核中；租户开启审批则发起审批，关闭则由有「生效」权限的人直接生效。
    /// 生效时同一版本链原来生效的版本自动失效。
    /// </summary>
    public async Task<Result<SubmitRoutingResponse>> SubmitAsync(Guid id, SubmitRoutingRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (RequireUser() is { } unauthorized)
        {
            return unauthorized;
        }

        try
        {
            return await repository.ExecuteInTransactionAsync<Result<SubmitRoutingResponse>>(
                async token =>
                {
                    if (await repository.FindAsync(id, token).ConfigureAwait(false) is not { } routing)
                    {
                        return AppError.NotFound();
                    }

                    var submitted = await stateMachine.FireAsync(RoutingObject.Code, routing.Id, routing.Status, RoutingActions.Submit, routing, token).ConfigureAwait(false);
                    if (submitted.IsFailure)
                    {
                        return submitted.Error;
                    }

                    var checkedRouting = await CheckForReleaseAsync(routing, token).ConfigureAwait(false);
                    if (checkedRouting.IsFailure)
                    {
                        return checkedRouting.Error;
                    }

                    var now = timeProvider.GetUtcNow();
                    var userId = tenantContext.UserId!.Value;
                    routing.SetStatus(submitted.Value.To, now, userId);

                    if (await approval.IsEnabledAsync(RoutingObject.Code, token).ConfigureAwait(false))
                    {
                        await repository.SaveChangesAsync(token).ConfigureAwait(false);
                        var started = await approval.SubmitAsync(RoutingObject.Code, routing.Id, routing.Code, request.DepartmentId, token).ConfigureAwait(false);
                        return started.IsFailure
                            ? started.Error
                            : new SubmitRoutingResponse { Status = routing.Status, ApprovalInstanceId = started.Value.InstanceId, ApprovalStatus = started.Value.Status };
                    }

                    // 审批关闭：由当前用户直接生效，需要「生效」动作的权限
                    var approved = await stateMachine.FireAsync(RoutingObject.Code, routing.Id, routing.Status, RoutingActions.Approve, routing, token).ConfigureAwait(false);
                    if (approved.IsFailure)
                    {
                        return approved.Error;
                    }

                    await ActivateAsync(routing, approved.Value.To, token).ConfigureAwait(false);
                    await repository.SaveChangesAsync(token).ConfigureAwait(false);
                    return new SubmitRoutingResponse { Status = routing.Status };
                },
                result => result.IsSuccess,
                cancellationToken).ConfigureAwait(false);
        }
        catch (ConcurrencyConflictException)
        {
            return CommonErrors.ConcurrencyConflict;
        }
        catch (RoutingActiveConflictException)
        {
            return CommonErrors.ConcurrencyConflict;
        }
    }

    /// <summary>失效：已生效 → 已失效（其适用物料此后没有生效路线，直到新版或其他路线生效）。</summary>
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
                    if (await repository.FindAsync(id, token).ConfigureAwait(false) is not { } routing)
                    {
                        return AppError.NotFound();
                    }

                    var fired = await stateMachine.FireAsync(RoutingObject.Code, routing.Id, routing.Status, RoutingActions.Deactivate, routing, token).ConfigureAwait(false);
                    if (fired.IsFailure)
                    {
                        return fired.Error;
                    }

                    routing.SetStatus(fired.Value.To, timeProvider.GetUtcNow(), tenantContext.UserId!.Value);
                    await repository.SaveChangesAsync(token).ConfigureAwait(false);
                    return await ToRecordAsync(routing, fields, token).ConfigureAwait(false);
                },
                result => result.IsSuccess,
                cancellationToken).ConfigureAwait(false);
        }
        catch (ConcurrencyConflictException)
        {
            return CommonErrors.ConcurrencyConflict;
        }
    }

    /// <summary>新建版本：复制已生效 / 已失效的路线的表头、适用物料与全部工序行，得到一个草稿（编码按编码规则新取，版本号取请求的或下一个空闲的）。</summary>
    public async Task<Result<RecordData>> CreateVersionAsync(Guid id, CreateRoutingVersionRequest request, CancellationToken cancellationToken)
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

        if (source.Status is not (RoutingStatuses.Active or RoutingStatuses.Inactive))
        {
            return new AppError(RoutingErrors.CannotCreateVersion);
        }

        var versionNo = string.IsNullOrWhiteSpace(request.VersionNo)
            ? await NextVersionNoAsync(source.LineageId, cancellationToken).ConfigureAwait(false)
            : request.VersionNo.Trim();

        var mode = await numbering.GetModeAsync(RoutingObject.Code, cancellationToken).ConfigureAwait(false);
        if (mode.IsFailure)
        {
            return mode.Error;
        }

        // 手工编码方式没有可复制的编码：新版本沿用「原编码-版本号」避免与原件冲突；按规则自动生成时由规则决定
        var requested = mode.Value == NumberingMode.Manual ? VersionedCodes.Compose(source.Code, source.VersionNo, versionNo, Routing.CodeMaxLength) : null;
        var now = timeProvider.GetUtcNow();
        var userId = tenantContext.UserId!.Value;
        var resolved = await numbering.ResolveCodeAsync(RoutingObject.Code, requested, null, cancellationToken).ConfigureAwait(false);
        if (resolved.IsFailure)
        {
            return resolved.Error;
        }

        var created = Routing.Create(resolved.Value, source.Name, versionNo, null, source.Remark, (JsonObject)source.Ext.DeepClone(), source.Id, source.LineageId, now, userId);
        if (created.IsFailure)
        {
            return created.Error;
        }

        var routing = created.Value;
        foreach (var material in source.Materials)
        {
            routing.AddMaterial(RoutingMaterial.Create(material.MaterialId, (JsonObject)material.Ext.DeepClone()));
        }

        var steps = new List<RoutingStep>(source.Steps.Count);
        foreach (var step in source.Steps)
        {
            var entity = RoutingStep.Create(step.ProcessId, step.SetupHours, step.UnitHours, step.StandardBatch, step.StandardHours, step.ProcessingType, step.Remark, (JsonObject)step.Ext.DeepClone());
            routing.AddStep(entity);
            steps.Add(entity);
        }

        routing.RenumberSteps(steps);
        try
        {
            var conflict = await repository.ExecuteInTransactionAsync<AppError?>(token => SaveNewAsync(routing, token), cancellationToken).ConfigureAwait(false);
            if (conflict is not null)
            {
                return conflict;
            }
        }
        catch (RoutingCodeDuplicatedException)
        {
            return CodeDuplicated(routing.Code);
        }
        catch (RoutingVersionDuplicatedException)
        {
            return VersionDuplicated(routing.VersionNo);
        }
        catch (RoutingRelationViolatedException)
        {
            return ReferenceInvalid();
        }

        return await repository.ExecuteInTransactionAsync<Result<RecordData>>(
            async token => await ToRecordAsync(routing, fields, token).ConfigureAwait(false),
            cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// 审批结果回调（<c>RoutingApprovalCallback</c>）：通过 → 生效（同一版本链旧版失效）；驳回 / 撤回 → 回到草稿。
    /// 在审批事务内执行，失败则审批一并回滚；状态流转用系统触发（审批人不一定有工艺路线的动作权限，ADR 0053 #7）。
    /// </summary>
    public async Task<Result> ApplyApprovalResultAsync(Guid id, string action, CancellationToken cancellationToken)
    {
        try
        {
            return await repository.ExecuteInTransactionAsync<Result>(
                async token =>
                {
                    if (await repository.FindAsync(id, token).ConfigureAwait(false) is not { } routing)
                    {
                        return AppError.NotFound();
                    }

                    var fired = await stateMachine.FireAsSystemAsync(RoutingObject.Code, routing.Id, routing.Status, action, routing, token).ConfigureAwait(false);
                    if (fired.IsFailure)
                    {
                        return fired.Error;
                    }

                    if (action == RoutingActions.Approve)
                    {
                        // 审核期间物料 / 工序状态、其他路线的生效情况可能变了：生效前再校验一遍
                        var checkedRouting = await CheckForReleaseAsync(routing, token).ConfigureAwait(false);
                        if (checkedRouting.IsFailure)
                        {
                            return checkedRouting.Error;
                        }

                        await ActivateAsync(routing, fired.Value.To, token).ConfigureAwait(false);
                    }
                    else
                    {
                        routing.SetStatus(fired.Value.To, timeProvider.GetUtcNow(), tenantContext.UserId ?? routing.UpdatedBy);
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
        catch (RoutingActiveConflictException)
        {
            return CommonErrors.ConcurrencyConflict;
        }
    }

    /// <summary>数量的接口表示：去掉多余尾零的十进制字符串（与 <see cref="QuantityRounding"/> 一致）。</summary>
    public static string Wire(decimal value) => (value / 1.0000000000000000000000000000m).ToString(CultureInfo.InvariantCulture);

    /// <summary>候选项与显示用的工序名：「编号 名称」。</summary>
    public static string ProcessLabel(Process process)
    {
        ArgumentNullException.ThrowIfNull(process);
        return $"{process.Code} {process.Name}";
    }

    private async Task<AppError?> SaveNewAsync(Routing routing, CancellationToken cancellationToken)
    {
        if (await repository.CodeExistsAsync(routing.Code, cancellationToken).ConfigureAwait(false))
        {
            return CodeDuplicated(routing.Code);
        }

        if (await repository.VersionExistsAsync(routing.LineageId, routing.VersionNo, null, cancellationToken).ConfigureAwait(false))
        {
            return VersionDuplicated(routing.VersionNo);
        }

        repository.Add(routing);
        foreach (var material in routing.Materials)
        {
            repository.AddMaterial(material);
        }

        foreach (var step in routing.Steps)
        {
            repository.AddStep(step);
        }

        await repository.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        return null;
    }

    /// <summary>生效：写入状态，同一版本链原来生效的版本自动失效（F-B05 规则 1：新版生效、旧版失效）。</summary>
    private async Task ActivateAsync(Routing routing, string newStatus, CancellationToken cancellationToken)
    {
        var now = timeProvider.GetUtcNow();
        var userId = tenantContext.UserId ?? routing.UpdatedBy;
        var previousActive = await repository.FindActiveByLineageAsync(routing.LineageId, routing.Id, cancellationToken).ConfigureAwait(false);
        foreach (var previous in previousActive)
        {
            previous.SetStatus(RoutingStatuses.Inactive, now, userId);
        }

        if (previousActive.Count > 0)
        {
            // 部分唯一索引不可延迟：先把旧版落库为失效，再让新版生效，不依赖 EF 的更新顺序
            await repository.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        }

        routing.SetStatus(newStatus, now, userId);
    }

    /// <summary>提交 / 生效前对已保存的路线再做一遍完整校验（物料与工序状态、至少一道工序、适用物料是否已在其他路线的生效版本里）。</summary>
    private async Task<Result> CheckForReleaseAsync(Routing routing, CancellationToken cancellationToken)
    {
        if (routing.Steps.Count == 0)
        {
            return AppError.Validation(FieldError.Validation(RoutingFields.Steps, "validation.min_rows", new Dictionary<string, object?>(StringComparer.Ordinal) { ["min"] = 1 }));
        }

        var materialDrafts = routing.Materials.OrderBy(row => row.Id).Select((row, index) => MaterialDraft.From(index, row)).ToList();
        var prepared = await PrepareAsync(materialDrafts, [.. routing.Steps.Select((step, index) => StepDraft.From(index, step))], cancellationToken).ConfigureAwait(false);
        if (prepared.IsFailure)
        {
            return prepared.Error;
        }

        if (materialDrafts.Count == 0)
        {
            return Result.Ok();
        }

        var conflicts = await repository.FindMaterialConflictsAsync([.. materialDrafts.Select(draft => draft.MaterialId)], routing.LineageId, cancellationToken).ConfigureAwait(false);
        if (conflicts.Count == 0)
        {
            return Result.Ok();
        }

        var materials = await repository.FindMaterialsAsync([.. conflicts.Select(conflict => conflict.MaterialId).Distinct()], cancellationToken).ConfigureAwait(false);
        var errors = new List<FieldError>();
        foreach (var draft in materialDrafts)
        {
            if (conflicts.FirstOrDefault(conflict => conflict.MaterialId == draft.MaterialId) is { } found)
            {
                errors.Add(FieldError.FromCode(
                    $"{RoutingFields.Materials}[{draft.Index}].{RoutingMaterialFields.MaterialId}",
                    RoutingErrors.MaterialConflict,
                    new Dictionary<string, object?>(StringComparer.Ordinal)
                    {
                        ["material"] = materials.TryGetValue(found.MaterialId, out var material) ? material.Code : found.MaterialId.ToString("D"),
                        ["routing"] = found.RoutingCode,
                    }));
            }
        }

        return AppError.Validation(errors);
    }

    /// <summary>
    /// 业务校验：适用物料存在、启用且不重复；工序存在且启用；加工类型缺省取工序的；标准工时按公式求值（内核公式引擎）。在事务内调用。
    /// 所有行级问题一并返回，字段路径 <c>materials[i].xxx</c> / <c>steps[i].xxx</c>。
    /// </summary>
    private async Task<Result<PreparedRouting>> PrepareAsync(IReadOnlyList<MaterialDraft> materialDrafts, IReadOnlyList<StepDraft> stepDrafts, CancellationToken cancellationToken)
    {
        var materials = await repository.FindMaterialsAsync([.. materialDrafts.Select(draft => draft.MaterialId).Where(id => id != Guid.Empty).Distinct()], cancellationToken).ConfigureAwait(false);
        var processes = await repository.FindProcessesAsync([.. stepDrafts.Select(draft => draft.ProcessId).Where(id => id != Guid.Empty).Distinct()], cancellationToken).ConfigureAwait(false);

        var errors = new List<FieldError>();
        var seen = new HashSet<Guid>();
        var preparedMaterials = new List<MaterialDraft>(materialDrafts.Count);
        foreach (var draft in materialDrafts)
        {
            var path = $"{RoutingFields.Materials}[{draft.Index}].{RoutingMaterialFields.MaterialId}";
            if (!materials.TryGetValue(draft.MaterialId, out var material))
            {
                errors.Add(FieldError.Validation(path, "validation.reference_invalid"));
                continue;
            }

            if (material.Status != MaterialStatuses.Active)
            {
                // 只有「启用」的物料可被工艺路线选用（PRD F-B03）
                errors.Add(FieldError.FromCode(path, CommonErrors.RecordDisabled, new Dictionary<string, object?>(StringComparer.Ordinal) { ["name"] = material.Name }));
                continue;
            }

            if (!seen.Add(draft.MaterialId))
            {
                errors.Add(FieldError.Validation(path, "validation.duplicated"));
                continue;
            }

            preparedMaterials.Add(draft);
        }

        var preparedSteps = new List<PreparedStep>(stepDrafts.Count);
        foreach (var draft in stepDrafts)
        {
            var path = $"{RoutingFields.Steps}[{draft.Index}]";
            if (!processes.TryGetValue(draft.ProcessId, out var process))
            {
                errors.Add(FieldError.Validation($"{path}.{RoutingStepFields.ProcessId}", "validation.reference_invalid"));
                continue;
            }

            if (!process.IsEnabled)
            {
                errors.Add(FieldError.FromCode($"{path}.{RoutingStepFields.ProcessId}", CommonErrors.RecordDisabled, new Dictionary<string, object?>(StringComparer.Ordinal) { ["name"] = process.Name }));
                continue;
            }

            var processingType = draft.ProcessingType ?? process.ProcessingType;
            if (!ProcessingTypes.All.Contains(processingType))
            {
                errors.Add(FieldError.Validation($"{path}.{RoutingStepFields.ProcessingType}", "validation.option_invalid"));
                continue;
            }

            // 标准批量按契约 §3.5 的固定精度取整（整数，向上取），再代入公式
            var batch = QuantityRounding.Round(draft.StandardBatch, 0, RoundingRule.Up);
            var standardHours = ComputeStandardHours(draft with { StandardBatch = batch }, path, errors);
            if (standardHours is null)
            {
                continue;
            }

            preparedSteps.Add(new PreparedStep(draft, processingType, batch, standardHours.Value));
        }

        return errors.Count > 0 ? AppError.Validation(errors) : new PreparedRouting(preparedMaterials, preparedSteps);
    }

    /// <summary>用公式引擎求标准工时并按 <see cref="RoutingStep.HoursScale"/> 位小数四舍五入；失败时把原因记成该行 <c>standardHours</c> 的字段错误并返回空。</summary>
    private decimal? ComputeStandardHours(StepDraft draft, string path, List<FieldError> errors)
    {
        var field = $"{path}.{RoutingStepFields.StandardHours}";
        var evaluated = formulaEngine.Evaluate(
            RoutingFormulas.StandardHours,
            _standardHoursSchema,
            FieldType.Decimal,
            new Dictionary<string, object?>(StringComparer.Ordinal)
            {
                [RoutingStepFields.SetupHours] = draft.SetupHours,
                [RoutingStepFields.UnitHours] = draft.UnitHours,
                [RoutingStepFields.StandardBatch] = draft.StandardBatch,
            });
        if (evaluated.IsFailure)
        {
            errors.Add(FieldError.FromCode(field, evaluated.Error.Code));
            return null;
        }

        if (evaluated.Value.Value is not decimal raw)
        {
            errors.Add(FieldError.FromCode(field, FormulaErrors.EvaluationFailed));
            return null;
        }

        var rounded = QuantityRounding.Round(raw, RoutingStep.HoursScale, RoundingRule.HalfUp);
        if (rounded is < 0 or > RoutingStep.HoursMax)
        {
            errors.Add(FieldError.Validation(field, "validation.range", new Dictionary<string, object?>(StringComparer.Ordinal) { ["min"] = 0, ["max"] = RoutingStep.HoursMax }));
            return null;
        }

        return rounded;
    }

    private static void AddChildren(Routing routing, PreparedRouting prepared)
    {
        foreach (var draft in prepared.Materials)
        {
            routing.AddMaterial(RoutingMaterial.Create(draft.MaterialId, draft.Ext));
        }

        var steps = new List<RoutingStep>(prepared.Steps.Count);
        foreach (var step in prepared.Steps)
        {
            var entity = NewStep(step);
            routing.AddStep(entity);
            steps.Add(entity);
        }

        routing.RenumberSteps(steps);
    }

    private static RoutingStep NewStep(PreparedStep step) =>
        RoutingStep.Create(step.Draft.ProcessId, step.Draft.SetupHours, step.Draft.UnitHours, step.StandardBatch, step.StandardHours, step.ProcessingType, step.Draft.Remark, step.Draft.Ext);

    /// <summary>按 <c>id</c> 对比后应用适用物料：新增、修改、删除。</summary>
    private void ApplyMaterials(Routing routing, IReadOnlyList<MaterialDraft> prepared, Dictionary<Guid, RoutingMaterial> existing)
    {
        var keep = prepared.Where(draft => draft.Id is not null).Select(draft => draft.Id!.Value).ToHashSet();
        foreach (var removed in existing.Where(pair => !keep.Contains(pair.Key)).Select(pair => pair.Value).ToList())
        {
            routing.RemoveMaterial(removed);
            repository.RemoveMaterial(removed);
        }

        foreach (var draft in prepared)
        {
            if (draft.Id is { } rowId)
            {
                existing[rowId].Update(draft.MaterialId, draft.Ext);
            }
            else
            {
                var entity = RoutingMaterial.Create(draft.MaterialId, draft.Ext);
                routing.AddMaterial(entity);
                repository.AddMaterial(entity);
            }
        }
    }

    /// <summary>按 <c>id</c> 对比后应用工序行：新增、修改、删除，并按提交顺序重排顺序号。</summary>
    private void ApplySteps(Routing routing, IReadOnlyList<PreparedStep> prepared, Dictionary<Guid, RoutingStep> existing)
    {
        var keep = prepared.Where(step => step.Draft.Id is not null).Select(step => step.Draft.Id!.Value).ToHashSet();
        foreach (var removed in existing.Where(pair => !keep.Contains(pair.Key)).Select(pair => pair.Value).ToList())
        {
            routing.RemoveStep(removed);
            repository.RemoveStep(removed);
        }

        var ordered = new List<RoutingStep>(prepared.Count);
        foreach (var step in prepared)
        {
            if (step.Draft.Id is { } rowId)
            {
                var entity = existing[rowId];
                entity.Update(step.Draft.ProcessId, step.Draft.SetupHours, step.Draft.UnitHours, step.StandardBatch, step.StandardHours, step.ProcessingType, step.Draft.Remark, step.Draft.Ext);
                ordered.Add(entity);
            }
            else
            {
                var entity = NewStep(step);
                routing.AddStep(entity);
                repository.AddStep(entity);
                ordered.Add(entity);
            }
        }

        routing.RenumberSteps(ordered);
    }

    /// <summary>读出提交的适用物料行。行里缺省的列（只在修改既有行时）保持原值；<c>ext</c> 与既有行的自定义字段值合并。</summary>
    private async Task<Result<IReadOnlyList<MaterialDraft>>> ReadMaterialsAsync(
        IReadOnlyDictionary<string, JsonElement> values, Dictionary<Guid, RoutingMaterial> existing, ObjectFieldSet rowFields, CancellationToken cancellationToken)
    {
        if (!values.TryGetValue(RoutingFields.Materials, out var element) || element.ValueKind == JsonValueKind.Null)
        {
            return Result.Ok<IReadOnlyList<MaterialDraft>>([]);
        }

        var rows = DetailRows.Read(element) ?? throw new InvalidOperationException("子表行的形态应已由表单校验保证。");
        var drafts = new List<MaterialDraft>(rows.Count);
        for (var index = 0; index < rows.Count; index++)
        {
            var (id, row) = rows[index];
            existing.TryGetValue(id ?? Guid.Empty, out var original);

            var ext = await ReadRowExtAsync(row, original?.Ext, rowFields, cancellationToken).ConfigureAwait(false);
            if (ext.IsFailure)
            {
                return ext.Error;
            }

            var materialId = TryGuid(row, RoutingMaterialFields.MaterialId, out var present) is { } parsed
                ? parsed
                : present ? Guid.Empty : original?.MaterialId ?? Guid.Empty;
            drafts.Add(new MaterialDraft(index, id, materialId, ext.Value));
        }

        return drafts;
    }

    /// <summary>读出提交的工序行。行里缺省的列（只在修改既有行时）保持原值，标准批量缺省为 1；<c>ext</c> 与既有行的自定义字段值合并。</summary>
    private async Task<Result<IReadOnlyList<StepDraft>>> ReadStepsAsync(
        IReadOnlyDictionary<string, JsonElement> values, Dictionary<Guid, RoutingStep> existing, ObjectFieldSet rowFields, CancellationToken cancellationToken)
    {
        if (!values.TryGetValue(RoutingFields.Steps, out var element) || element.ValueKind == JsonValueKind.Null)
        {
            return Result.Ok<IReadOnlyList<StepDraft>>([]);
        }

        var rows = DetailRows.Read(element) ?? throw new InvalidOperationException("子表行的形态应已由表单校验保证。");
        var drafts = new List<StepDraft>(rows.Count);
        for (var index = 0; index < rows.Count; index++)
        {
            var (id, row) = rows[index];
            existing.TryGetValue(id ?? Guid.Empty, out var original);

            var ext = await ReadRowExtAsync(row, original?.Ext, rowFields, cancellationToken).ConfigureAwait(false);
            if (ext.IsFailure)
            {
                return ext.Error;
            }

            var processId = TryGuid(row, RoutingStepFields.ProcessId, out var present) is { } parsed
                ? parsed
                : present ? Guid.Empty : original?.ProcessId ?? Guid.Empty;

            // 加工类型：提交了就用提交的（显式清空则回到工序的缺省）；没提交时，工序没换沿用原值，换了或新增行由 PrepareAsync 取新工序的加工类型
            string? processingType = original is not null && original.ProcessId == processId ? original.ProcessingType : null;
            if (row.TryGetProperty(RoutingStepFields.ProcessingType, out var typeValue))
            {
                processingType = typeValue.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(typeValue.GetString()) ? typeValue.GetString() : null;
            }

            drafts.Add(new StepDraft(
                index,
                id,
                processId,
                Number(row, RoutingStepFields.SetupHours, original?.SetupHours, 0m),
                Number(row, RoutingStepFields.UnitHours, original?.UnitHours, 0m),
                Number(row, RoutingStepFields.StandardBatch, original?.StandardBatch, 1m),
                processingType,
                row.TryGetProperty(RoutingStepFields.Remark, out var remark) ? (remark.ValueKind == JsonValueKind.String ? remark.GetString() : null) : original?.Remark,
                ext.Value));
        }

        return drafts;

        // 省略才沿用原值（没有原值用默认值）；显式清空（null / 空串）按默认值
        static decimal Number(JsonElement row, string name, decimal? original, decimal fallback)
        {
            if (!row.TryGetProperty(name, out var value))
            {
                return original ?? fallback;
            }

            return value.ValueKind == JsonValueKind.String
                && decimal.TryParse(value.GetString(), NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var number)
                    ? number
                    : fallback;
        }
    }

    private async Task<Result<JsonObject>> ReadRowExtAsync(JsonElement row, JsonObject? original, ObjectFieldSet rowFields, CancellationToken cancellationToken)
    {
        var storedExt = original ?? [];
        var ext = row.TryGetProperty(ExtensionValues.ValuesKey, out var submittedExt)
            ? ExtensionValues.Merge(storedExt, submittedExt, rowFields)
            : Result.Ok(storedExt);
        if (ext.IsFailure)
        {
            return ext.Error;
        }

        var extReferences = await ReferenceExistence.CheckAsync(referenceResolvers, rowFields, ext.Value, original, cancellationToken).ConfigureAwait(false);
        return extReferences.IsFailure ? extReferences.Error : ext;
    }

    /// <summary>读取行里的 UUID 引用列：<paramref name="present"/> 表示提交了非空值；格式不对时返回空（随后按「引用无效」处理）。</summary>
    private static Guid? TryGuid(JsonElement row, string name, out bool present)
    {
        present = row.TryGetProperty(name, out var value) && value.ValueKind != JsonValueKind.Null;
        return present && value.ValueKind == JsonValueKind.String && Guid.TryParse(value.GetString(), out var id) ? id : null;
    }

    /// <summary>表头预置字段：文本为字符串或 <c>null</c>，日期为 <c>yyyy-MM-dd</c>。类型不符返回请求无效。</summary>
    private static HeaderInput ReadHeader(SaveRecordRequest request, out AppError? invalid)
    {
        AppError? problem = null;
        var input = new HeaderInput(
            Text(RoutingFields.Code),
            Text(RoutingFields.Name),
            Text(RoutingFields.VersionNo),
            Text(RoutingFields.EffectiveDate) is { } date && DateOnly.TryParseExact(date, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var effective) ? effective : null,
            Text(RoutingFields.Remark));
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

    private async Task<string> NextVersionNoAsync(Guid lineageId, CancellationToken cancellationToken)
    {
        var existing = await repository.ExecuteInTransactionAsync(token => repository.GetVersionNosAsync(lineageId, token), cancellationToken).ConfigureAwait(false);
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

    private async Task<RecordData> ToRecordAsync(Routing routing, RoutingFieldSets fields, CancellationToken cancellationToken)
    {
        var materials = await repository.FindMaterialsAsync([.. routing.Materials.Select(row => row.MaterialId).Distinct()], cancellationToken).ConfigureAwait(false);
        var processes = await repository.FindProcessesAsync([.. routing.Steps.Select(step => step.ProcessId).Distinct()], cancellationToken).ConfigureAwait(false);

        var values = new Dictionary<string, JsonElement>(StringComparer.Ordinal);
        AddIfVisible(RoutingFields.Code, routing.Code);
        AddIfVisible(RoutingFields.Name, routing.Name);
        AddIfVisible(RoutingFields.VersionNo, routing.VersionNo);
        AddIfVisible(RoutingFields.EffectiveDate, routing.EffectiveDate?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
        AddIfVisible(RoutingFields.Status, routing.Status);
        AddIfVisible(RoutingFields.Remark, routing.Remark);
        values[ExtensionValues.ValuesKey] = JsonSerializer.SerializeToElement(ExtensionValues.Visible(routing.Ext, fields.Header));

        var materialRows = new List<Dictionary<string, JsonElement>>();
        var materialDisplay = new Dictionary<string, IReadOnlyDictionary<string, JsonElement>>(StringComparer.Ordinal);
        foreach (var row in routing.Materials.OrderBy(row => row.Id))
        {
            var values1 = MaterialValues(row, fields.Material);
            values1["id"] = JsonSerializer.SerializeToElement(row.Id);
            materialRows.Add(values1);

            var labels = new Dictionary<string, JsonElement>(StringComparer.Ordinal);
            foreach (var (extKey, name) in await ReferenceExistence.DisplayAsync(referenceResolvers, fields.Material, row.Ext, cancellationToken).ConfigureAwait(false))
            {
                labels[extKey] = name;
            }

            if (materials.TryGetValue(row.MaterialId, out var material) && fields.Material.Fields.Any(field => field.Key == RoutingMaterialFields.MaterialId))
            {
                labels[RoutingMaterialFields.MaterialId] = JsonSerializer.SerializeToElement($"{material.Code} {material.Name}");
            }

            if (labels.Count > 0)
            {
                materialDisplay[row.Id.ToString("D")] = labels;
            }
        }

        values[RoutingFields.Materials] = JsonSerializer.SerializeToElement(materialRows);

        var stepRows = new List<Dictionary<string, JsonElement>>();
        var stepDisplay = new Dictionary<string, IReadOnlyDictionary<string, JsonElement>>(StringComparer.Ordinal);
        foreach (var step in routing.Steps.OrderBy(step => step.SeqNo))
        {
            var values2 = StepValues(step, fields.Step);
            values2["id"] = JsonSerializer.SerializeToElement(step.Id);
            stepRows.Add(values2);

            var labels = new Dictionary<string, JsonElement>(StringComparer.Ordinal);
            foreach (var (extKey, name) in await ReferenceExistence.DisplayAsync(referenceResolvers, fields.Step, step.Ext, cancellationToken).ConfigureAwait(false))
            {
                labels[extKey] = name;
            }

            if (processes.TryGetValue(step.ProcessId, out var process) && fields.Step.Fields.Any(field => field.Key == RoutingStepFields.ProcessId))
            {
                labels[RoutingStepFields.ProcessId] = JsonSerializer.SerializeToElement(ProcessLabel(process));
            }

            if (labels.Count > 0)
            {
                stepDisplay[step.Id.ToString("D")] = labels;
            }
        }

        values[RoutingFields.Steps] = JsonSerializer.SerializeToElement(stepRows);

        var display = new Dictionary<string, JsonElement>(StringComparer.Ordinal);
        foreach (var (key, name) in await ReferenceExistence.DisplayAsync(referenceResolvers, fields.Header, routing.Ext, cancellationToken).ConfigureAwait(false))
        {
            display[key] = name;
        }

        var detailDisplay = new Dictionary<string, IReadOnlyDictionary<string, IReadOnlyDictionary<string, JsonElement>>>(StringComparer.Ordinal);
        if (materialDisplay.Count > 0)
        {
            detailDisplay[RoutingFields.Materials] = materialDisplay;
        }

        if (stepDisplay.Count > 0)
        {
            detailDisplay[RoutingFields.Steps] = stepDisplay;
        }

        return new RecordData
        {
            Id = routing.Id,
            Version = routing.Version,
            Values = values,
            Display = display.Count == 0 ? null : display,
            DetailDisplay = detailDisplay.Count == 0 ? null : detailDisplay,
        };

        void AddIfVisible(string key, object? value)
        {
            if (fields.Header.Fields.Any(field => field.Key == key))
            {
                values[key] = JsonSerializer.SerializeToElement(value);
            }
        }
    }

    /// <summary>一行适用物料的值（不含 <c>id</c>）；字段清单里没有的预置列（被字段权限隐藏）不返回。</summary>
    private static Dictionary<string, JsonElement> MaterialValues(RoutingMaterial row, ObjectFieldSet rowFields)
    {
        var values = new Dictionary<string, JsonElement>(StringComparer.Ordinal);
        if (rowFields.Fields.Any(field => field.Key == RoutingMaterialFields.MaterialId))
        {
            values[RoutingMaterialFields.MaterialId] = JsonSerializer.SerializeToElement(row.MaterialId);
        }

        values[ExtensionValues.ValuesKey] = JsonSerializer.SerializeToElement(ExtensionValues.Visible(row.Ext, rowFields));
        return values;
    }

    /// <summary>一行工序的值（不含 <c>id</c>）；字段清单里没有的预置列（被字段权限隐藏）不返回。</summary>
    private static Dictionary<string, JsonElement> StepValues(RoutingStep step, ObjectFieldSet rowFields)
    {
        var values = new Dictionary<string, JsonElement>(StringComparer.Ordinal);
        AddIfVisible(RoutingStepFields.SeqNo, step.SeqNo);
        AddIfVisible(RoutingStepFields.ProcessId, step.ProcessId);
        AddIfVisible(RoutingStepFields.SetupHours, Wire(step.SetupHours));
        AddIfVisible(RoutingStepFields.UnitHours, Wire(step.UnitHours));
        AddIfVisible(RoutingStepFields.StandardBatch, Wire(step.StandardBatch));
        AddIfVisible(RoutingStepFields.StandardHours, Wire(step.StandardHours));
        AddIfVisible(RoutingStepFields.ProcessingType, step.ProcessingType);
        AddIfVisible(RoutingStepFields.Remark, step.Remark);
        values[ExtensionValues.ValuesKey] = JsonSerializer.SerializeToElement(ExtensionValues.Visible(step.Ext, rowFields));
        return values;

        void AddIfVisible(string key, object? value)
        {
            if (rowFields.Fields.Any(field => field.Key == key))
            {
                values[key] = JsonSerializer.SerializeToElement(value);
            }
        }
    }

    private static Dictionary<string, IReadOnlyList<KeyValuePair<Guid, IReadOnlyDictionary<string, JsonElement>>>> PreviousRows(Routing routing, RoutingFieldSets fields) =>
        new(StringComparer.Ordinal)
        {
            [RoutingFields.Materials] =
            [
                .. routing.Materials.OrderBy(row => row.Id).Select(row => new KeyValuePair<Guid, IReadOnlyDictionary<string, JsonElement>>(row.Id, MaterialValues(row, fields.Material))),
            ],
            [RoutingFields.Steps] =
            [
                .. routing.Steps.OrderBy(step => step.SeqNo)
                    .Select(step => new KeyValuePair<Guid, IReadOnlyDictionary<string, JsonElement>>(step.Id, StepValues(step, fields.Step))),
            ],
        };

    /// <summary>表头与两张子表的字段清单，已按当前用户的字段权限处理（F-K07）。</summary>
    private async Task<RoutingFieldSets> GetFieldsAsync(CancellationToken cancellationToken)
    {
        var header = await GetObjectFieldsAsync(RoutingObject.Code, cancellationToken).ConfigureAwait(false);
        var material = await GetObjectFieldsAsync(RoutingMaterialObject.Code, cancellationToken).ConfigureAwait(false);
        var step = await GetObjectFieldsAsync(RoutingStepObject.Code, cancellationToken).ConfigureAwait(false);
        return new RoutingFieldSets(header, material, step);
    }

    private async Task<ObjectFieldSet> GetObjectFieldsAsync(string objectCode, CancellationToken cancellationToken)
    {
        var fields = await fieldProvider.GetAsync(objectCode, cancellationToken).ConfigureAwait(false)
            ?? throw new InvalidOperationException($"业务对象 {objectCode} 未登记到元数据内核。");
        return fields.Apply(await fieldAccess.GetAsync(objectCode, cancellationToken).ConfigureAwait(false));
    }

    private async Task<FormSchema> BuildSchemaAsync(FormMode mode, CancellationToken cancellationToken) =>
        await ObjectFormSchema.BuildAsync(RoutingObject.Code, mode, registry, fieldProvider, fieldAccess, formLayouts, cancellationToken).ConfigureAwait(false)
            ?? throw new InvalidOperationException($"业务对象 {RoutingObject.Code} 未登记到元数据内核。");

    private AppError? RequireUser() =>
        tenantContext.IsResolved && tenantContext.UserId is not null ? null : new AppError(AuthErrors.SessionExpired);

    private static AppError CodeDuplicated(string code) =>
        new(CommonErrors.CodeDuplicated, new Dictionary<string, object?>(StringComparer.Ordinal) { ["code"] = code });

    private static AppError VersionDuplicated(string versionNo) =>
        AppError.Validation(FieldError.FromCode(RoutingFields.VersionNo, RoutingErrors.VersionDuplicated, new Dictionary<string, object?>(StringComparer.Ordinal) { ["versionNo"] = versionNo }));

    private static AppError ReferenceInvalid() =>
        AppError.Validation(FieldError.Validation(RoutingFields.Materials, "validation.reference_invalid"));

    private sealed record HeaderInput(string? Code, string? Name, string? VersionNo, DateOnly? EffectiveDate, string? Remark);

    private sealed record RoutingFieldSets(ObjectFieldSet Header, ObjectFieldSet Material, ObjectFieldSet Step);

    private sealed record PreparedRouting(IReadOnlyList<MaterialDraft> Materials, IReadOnlyList<PreparedStep> Steps);

    private sealed record PreparedStep(StepDraft Draft, string ProcessingType, decimal StandardBatch, decimal StandardHours);

    /// <summary>提交的一行适用物料（或既有的一行），尚未经业务校验。</summary>
    private sealed record MaterialDraft(int Index, Guid? Id, Guid MaterialId, JsonObject Ext)
    {
        public static MaterialDraft From(int index, RoutingMaterial row) => new(index, row.Id, row.MaterialId, row.Ext);
    }

    /// <summary>提交的一行工序（或既有的一行），尚未经业务校验；<see cref="ProcessingType"/> 为空表示取工序的缺省。</summary>
    private sealed record StepDraft(int Index, Guid? Id, Guid ProcessId, decimal SetupHours, decimal UnitHours, decimal StandardBatch, string? ProcessingType, string? Remark, JsonObject Ext)
    {
        public static StepDraft From(int index, RoutingStep step) =>
            new(index, step.Id, step.ProcessId, step.SetupHours, step.UnitHours, step.StandardBatch, step.ProcessingType, step.Remark, step.Ext);
    }

    /// <summary>新建版本时从来源路线复制所需的内容（事务之外使用，不持有被跟踪的实体）。</summary>
    private sealed record Snapshot(
        Guid Id, Guid LineageId, string Code, string Name, string VersionNo, string Status, string? Remark, JsonObject Ext,
        IReadOnlyList<SnapshotMaterial> Materials, IReadOnlyList<SnapshotStep> Steps)
    {
        public static Snapshot From(Routing routing) =>
            new(
                routing.Id,
                routing.LineageId,
                routing.Code,
                routing.Name,
                routing.VersionNo,
                routing.Status,
                routing.Remark,
                (JsonObject)routing.Ext.DeepClone(),
                [.. routing.Materials.OrderBy(row => row.Id).Select(row => new SnapshotMaterial(row.MaterialId, (JsonObject)row.Ext.DeepClone()))],
                [.. routing.Steps.OrderBy(step => step.SeqNo).Select(step => new SnapshotStep(step.ProcessId, step.SetupHours, step.UnitHours, step.StandardBatch, step.StandardHours, step.ProcessingType, step.Remark, (JsonObject)step.Ext.DeepClone()))]);
    }

    private sealed record SnapshotMaterial(Guid MaterialId, JsonObject Ext);

    private sealed record SnapshotStep(Guid ProcessId, decimal SetupHours, decimal UnitHours, decimal StandardBatch, decimal StandardHours, string ProcessingType, string? Remark, JsonObject Ext);
}
