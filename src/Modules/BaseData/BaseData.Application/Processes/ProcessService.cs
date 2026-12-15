using System.Text.Json;
using System.Text.Json.Nodes;
using BaseData.Contracts.Processes;
using BaseData.Contracts.Users;
using BaseData.Domain.Processes;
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

namespace BaseData.Application.Processes;

/// <summary>
/// 工序用例（F-B04，BE-209）：表头 + 两个单列子表（报工权限 → 用户，不良品项 → 不良品项）的整单保存（契约 §4.4、ADR 0062）。
/// 子表按行 <c>id</c> 对比（新增 / 修改 / 删除），同一目标不能重复；新选用的用户 / 不良品项须存在且启用，已有行保留后来被停用的目标。
/// 报工权限没有行表示「所有」用户可报工。一个命令一个事务；列表查询与导出走内核动态列表。
/// </summary>
public sealed class ProcessService(
    IProcessRepository repository,
    IProcessReferences usage,
    INumberingService numbering,
    IBusinessObjectRegistry registry,
    IObjectFieldProvider fieldProvider,
    IFieldAccessProvider fieldAccess,
    IFormLayoutProvider formLayouts,
    IEnumerable<IReferenceDisplayResolver> referenceResolvers,
    IAttachmentService attachments,
    IDynamicListService listService,
    ITenantContext tenantContext,
    TimeProvider timeProvider)
{
    private static readonly RowKind _reportUsers = new(ProcessFields.ReportUsers, ProcessRowFields.UserId, ProcessReportUserObject.Code);
    private static readonly RowKind _defectItems = new(ProcessFields.DefectItems, ProcessRowFields.DefectItemId, ProcessDefectItemObject.Code);

    public async Task<Result<RecordData>> GetAsync(Guid id, CancellationToken cancellationToken)
    {
        if (!tenantContext.IsResolved)
        {
            return AuthErrors.SessionExpired;
        }

        var fields = await GetFieldsAsync(cancellationToken).ConfigureAwait(false);
        return await repository.ExecuteInTransactionAsync<Result<RecordData>>(
            async token => await repository.FindAsync(id, token).ConfigureAwait(false) is { } process
                ? await ToRecordAsync(process, fields, token).ConfigureAwait(false)
                : AppError.NotFound(),
            cancellationToken).ConfigureAwait(false);
    }

    /// <summary>候选项：只含启用的工序，标签为「编号 名称」，<c>attrs.processingType</c> 带出加工类型（工艺路线行默认值）。</summary>
    public async Task<Result<LookupResponse>> LookupAsync(string? keyword, int? page, int? pageSize, CancellationToken cancellationToken)
    {
        if (!tenantContext.IsResolved)
        {
            return AuthErrors.SessionExpired;
        }

        var (currentPage, size) = Paging.Normalize(page, pageSize);
        return await repository.ExecuteInTransactionAsync<Result<LookupResponse>>(
            async token =>
            {
                var (items, total) = await repository.LookupAsync(keyword, currentPage, size, token).ConfigureAwait(false);
                return new LookupResponse
                {
                    Items =
                    [
                        .. items.Select(process => new LookupItem
                        {
                            Id = process.Id,
                            Label = $"{process.Code} {process.Name}",
                            Attrs = new Dictionary<string, JsonElement>(StringComparer.Ordinal) { ["processingType"] = JsonSerializer.SerializeToElement(process.ProcessingType) },
                        }),
                    ],
                    Total = total,
                    Page = currentPage,
                    PageSize = size,
                };
            },
            cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// 报工用户候选（引用字段 <c>lookupUrl</c>）：只含启用的用户，标签为姓名；不受用户数据范围限制，
    /// 因为选择报工用户的人（工艺员）通常没有查看用户列表的权限，且这里只暴露 ID 与姓名。
    /// </summary>
    public async Task<Result<LookupResponse>> LookupUsersAsync(string? keyword, int? page, int? pageSize, CancellationToken cancellationToken)
    {
        if (!tenantContext.IsResolved)
        {
            return AuthErrors.SessionExpired;
        }

        var (currentPage, size) = Paging.Normalize(page, pageSize);
        return await repository.ExecuteInTransactionAsync<Result<LookupResponse>>(
            async token =>
            {
                var (items, total) = await repository.LookupUsersAsync(keyword, currentPage, size, token).ConfigureAwait(false);
                return new LookupResponse
                {
                    Items = [.. items.Select(user => new LookupItem { Id = user.Id, Label = user.Name })],
                    Total = total,
                    Page = currentPage,
                    PageSize = size,
                };
            },
            cancellationToken).ConfigureAwait(false);
    }

    public Task<Result<ListQueryResponse>> QueryAsync(ListQueryRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        return listService.QueryAsync(ProcessObject.Code, request, cancellationToken);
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

        var mode = await numbering.GetModeAsync(ProcessObject.Code, cancellationToken).ConfigureAwait(false);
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
                return AppError.Validation([FieldError.Validation(ProcessFields.Code, "validation.required"), .. error.FieldErrors]);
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

        var extReferences = await CheckExtAsync(ProcessObject.Code, fields.Header, headerExt.Value, null, cancellationToken).ConfigureAwait(false);
        if (extReferences.IsFailure)
        {
            return extReferences.Error;
        }

        var users = await ReadRowsAsync(request.Values, _reportUsers, [], fields.ReportUser, cancellationToken).ConfigureAwait(false);
        if (users.IsFailure)
        {
            return users.Error;
        }

        var defects = await ReadRowsAsync(request.Values, _defectItems, [], fields.DefectItem, cancellationToken).ConfigureAwait(false);
        if (defects.IsFailure)
        {
            return defects.Error;
        }

        var prepared = await repository.ExecuteInTransactionAsync(
            token => PrepareAsync(users.Value, defects.Value, [], [], token), cancellationToken).ConfigureAwait(false);
        if (prepared.IsFailure)
        {
            return prepared.Error;
        }

        var now = timeProvider.GetUtcNow();
        var userId = tenantContext.UserId!.Value; // RequireUser 已确认

        var code = input.Code;
        if (mode.Value != NumberingMode.Manual)
        {
            var dryRun = Process.Create("-", input.Name, input.ProcessingType, input.Status, headerExt.Value, now, userId);
            if (dryRun.IsFailure)
            {
                return dryRun.Error;
            }

            var resolved = await numbering.ResolveCodeAsync(ProcessObject.Code, input.Code, null, cancellationToken).ConfigureAwait(false);
            if (resolved.IsFailure)
            {
                return resolved.Error;
            }

            code = resolved.Value;
        }

        var created = Process.Create(code, input.Name, input.ProcessingType, input.Status, headerExt.Value, now, userId);
        if (created.IsFailure)
        {
            return created.Error;
        }

        var process = created.Value;
        foreach (var draft in users.Value)
        {
            process.AddReportUser(ProcessReportUser.Create(draft.TargetId, draft.Ext));
        }

        foreach (var draft in defects.Value)
        {
            process.AddDefectItem(ProcessDefectItem.Create(draft.TargetId, draft.Ext));
        }

        try
        {
            var duplicated = await repository.ExecuteInTransactionAsync(
                async token =>
                {
                    if (await repository.CodeExistsAsync(process.Code, token).ConfigureAwait(false))
                    {
                        return true;
                    }

                    repository.Add(process);
                    foreach (var row in process.ReportUsers)
                    {
                        repository.AddReportUser(row);
                    }

                    foreach (var row in process.DefectItems)
                    {
                        repository.AddDefectItem(row);
                    }

                    await repository.SaveChangesAsync(token).ConfigureAwait(false);
                    return false;
                },
                cancellationToken).ConfigureAwait(false);
            if (duplicated)
            {
                return CodeDuplicated(process.Code);
            }
        }
        catch (ProcessCodeDuplicatedException)
        {
            return CodeDuplicated(process.Code);
        }
        catch (ProcessRelationViolatedException)
        {
            return ReferenceInvalid();
        }

        return await repository.ExecuteInTransactionAsync(token => ToRecordAsync(process, fields, token), cancellationToken).ConfigureAwait(false);
    }

    /// <summary>修改（整单提交）：表头未提交的字段保持原值；子表未提交视为未修改，提交了就按行 <c>id</c> 对比。编号不可修改。</summary>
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
                    if (await repository.FindAsync(id, token).ConfigureAwait(false) is not { } process)
                    {
                        return AppError.NotFound();
                    }

                    if (request.Version is not { } version)
                    {
                        return AppError.Validation(FieldError.Validation("version", "validation.required"));
                    }

                    var current = await ToRecordAsync(process, fields, token).ConfigureAwait(false);
                    var validated = FormSubmission.Validate(schema, request.Values, current.Values, PreviousRows(process, fields));
                    if (validated.IsFailure)
                    {
                        return validated.Error;
                    }

                    var headerExt = request.Values.TryGetValue(ExtensionValues.ValuesKey, out var submittedExt)
                        ? ExtensionValues.Merge(process.Ext, submittedExt, fields.Header)
                        : Result.Ok(process.Ext);
                    if (headerExt.IsFailure)
                    {
                        return headerExt.Error;
                    }

                    var extReferences = await CheckExtAsync(ProcessObject.Code, fields.Header, headerExt.Value, process.Ext, token).ConfigureAwait(false);
                    if (extReferences.IsFailure)
                    {
                        return extReferences.Error;
                    }

                    var has = request.Values;
                    var existingUsers = process.ReportUsers.ToDictionary(row => row.Id);
                    var existingDefects = process.DefectItems.ToDictionary(row => row.Id);
                    var usersSubmitted = IsSubmitted(has, ProcessFields.ReportUsers);
                    var defectsSubmitted = IsSubmitted(has, ProcessFields.DefectItems);

                    var users = usersSubmitted
                        ? await ReadRowsAsync(has, _reportUsers, existingUsers.ToDictionary(pair => pair.Key, pair => (IProcessRow)pair.Value), fields.ReportUser, token).ConfigureAwait(false)
                        : Result.Ok<IReadOnlyList<RowDraft>>([]);
                    if (users.IsFailure)
                    {
                        return users.Error;
                    }

                    var defects = defectsSubmitted
                        ? await ReadRowsAsync(has, _defectItems, existingDefects.ToDictionary(pair => pair.Key, pair => (IProcessRow)pair.Value), fields.DefectItem, token).ConfigureAwait(false)
                        : Result.Ok<IReadOnlyList<RowDraft>>([]);
                    if (defects.IsFailure)
                    {
                        return defects.Error;
                    }

                    // 已有行的目标即使后来被停用也放行；只有新选用 / 改选的目标要求启用
                    var prepared = await PrepareAsync(
                        users.Value,
                        defects.Value,
                        process.ReportUsers.ToDictionary(row => row.Id, row => row.UserId),
                        process.DefectItems.ToDictionary(row => row.Id, row => row.DefectItemId),
                        token).ConfigureAwait(false);
                    if (prepared.IsFailure)
                    {
                        return prepared.Error;
                    }

                    var updated = process.Update(
                        has.ContainsKey(ProcessFields.Name) ? input.Name : process.Name,
                        has.ContainsKey(ProcessFields.ProcessingType) ? input.ProcessingType : process.ProcessingType,
                        has.ContainsKey(ProcessFields.Status) ? input.Status : process.Status,
                        headerExt.Value,
                        timeProvider.GetUtcNow(),
                        tenantContext.UserId!.Value); // RequireUser 已确认
                    if (updated.IsFailure)
                    {
                        return updated.Error;
                    }

                    if (usersSubmitted)
                    {
                        Apply(
                            users.Value,
                            [.. process.ReportUsers],
                            (target, ext) => ProcessReportUser.Create(target, ext),
                            row => { process.AddReportUser((ProcessReportUser)row); repository.AddReportUser((ProcessReportUser)row); },
                            row => { process.RemoveReportUser((ProcessReportUser)row); repository.RemoveReportUser((ProcessReportUser)row); });
                    }

                    if (defectsSubmitted)
                    {
                        Apply(
                            defects.Value,
                            [.. process.DefectItems],
                            (target, ext) => ProcessDefectItem.Create(target, ext),
                            row => { process.AddDefectItem((ProcessDefectItem)row); repository.AddDefectItem((ProcessDefectItem)row); },
                            row => { process.RemoveDefectItem((ProcessDefectItem)row); repository.RemoveDefectItem((ProcessDefectItem)row); });
                    }

                    repository.ExpectVersion(process, version);
                    await repository.SaveChangesAsync(token).ConfigureAwait(false);
                    return await ToRecordAsync(process, fields, token).ConfigureAwait(false);
                },
                cancellationToken).ConfigureAwait(false);
        }
        catch (ConcurrencyConflictException)
        {
            return CommonErrors.ConcurrencyConflict;
        }
        catch (ProcessRelationViolatedException)
        {
            return ReferenceInvalid();
        }
    }

    /// <summary>删除（连同子表行）。被工艺路线引用后不可删，只能停用。</summary>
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
                    if (await repository.FindAsync(id, token).ConfigureAwait(false) is not { } process)
                    {
                        return AppError.NotFound();
                    }

                    if (await usage.IsReferencedAsync(process.Id, token).ConfigureAwait(false))
                    {
                        return CommonErrors.RecordReferenced;
                    }

                    repository.Remove(process);
                    await repository.SaveChangesAsync(token).ConfigureAwait(false);
                    return Result.Ok();
                },
                cancellationToken).ConfigureAwait(false);
        }
        catch (ConcurrencyConflictException)
        {
            return AppError.NotFound();
        }
    }

    private static bool IsSubmitted(IReadOnlyDictionary<string, JsonElement> values, string key) =>
        values.TryGetValue(key, out var value) && value.ValueKind != JsonValueKind.Null;

    /// <summary>读出提交的子表行：解析目标 ID，行的 <c>ext</c> 与既有行合并并检查引用。</summary>
    private async Task<Result> CheckExtAsync(string objectCode, ObjectFieldSet fields, JsonObject ext, JsonObject? original, CancellationToken cancellationToken)
    {
        var references = await ReferenceExistence.CheckAsync(referenceResolvers, fields, ext, original, cancellationToken).ConfigureAwait(false);
        if (references.IsFailure)
        {
            return references.Error;
        }

        return await AttachmentFieldValues.CheckAsync(attachments, objectCode, fields, ext, original, cancellationToken).ConfigureAwait(false);
    }

    private async Task<Result<IReadOnlyList<RowDraft>>> ReadRowsAsync(
        IReadOnlyDictionary<string, JsonElement> values, RowKind kind, Dictionary<Guid, IProcessRow> existing, ObjectFieldSet rowFields, CancellationToken cancellationToken)
    {
        if (!IsSubmitted(values, kind.Key))
        {
            return Result.Ok<IReadOnlyList<RowDraft>>([]);
        }

        var rows = DetailRows.Read(values[kind.Key]) ?? throw new InvalidOperationException("子表行的形态应已由表单校验保证。");
        var drafts = new List<RowDraft>(rows.Count);
        for (var index = 0; index < rows.Count; index++)
        {
            var (id, row) = rows[index];
            existing.TryGetValue(id ?? Guid.Empty, out var original);

            var storedExt = original?.Ext ?? [];
            var ext = row.TryGetProperty(ExtensionValues.ValuesKey, out var submittedExt)
                ? ExtensionValues.Merge(storedExt, submittedExt, rowFields)
                : Result.Ok(storedExt);
            if (ext.IsFailure)
            {
                return ext.Error;
            }

            var extReferences = await CheckExtAsync(kind.ObjectCode, rowFields, ext.Value, original?.Ext, cancellationToken).ConfigureAwait(false);
            if (extReferences.IsFailure)
            {
                return extReferences.Error;
            }

            var target = row.TryGetProperty(kind.TargetField, out var value) && value.ValueKind == JsonValueKind.String && Guid.TryParse(value.GetString(), out var parsed)
                ? parsed
                : original?.TargetId ?? Guid.Empty;
            drafts.Add(new RowDraft(index, id, target, ext.Value, kind));
        }

        return drafts;
    }

    /// <summary>业务校验：同一子表目标不重复；目标须存在；新选用 / 改选的目标须启用。读事务内调用。</summary>
    private async Task<Result> PrepareAsync(
        IReadOnlyList<RowDraft> users, IReadOnlyList<RowDraft> defects, Dictionary<Guid, Guid> currentUsers, Dictionary<Guid, Guid> currentDefects, CancellationToken cancellationToken)
    {
        var userRefs = await repository.FindUsersAsync([.. users.Select(draft => draft.TargetId).Distinct()], cancellationToken).ConfigureAwait(false);
        var defectRefs = await repository.FindDefectItemsAsync([.. defects.Select(draft => draft.TargetId).Distinct()], cancellationToken).ConfigureAwait(false);

        foreach (var (drafts, current, exists, enabledName) in new (IReadOnlyList<RowDraft>, Dictionary<Guid, Guid>, Func<Guid, bool>, Func<Guid, (bool Enabled, string Name)>)[]
        {
            (users, currentUsers, userRefs.ContainsKey, id => (userRefs[id].IsEnabled, userRefs[id].Name)),
            (defects, currentDefects, defectRefs.ContainsKey, id => (defectRefs[id].IsEnabled, defectRefs[id].Name)),
        })
        {
            var seen = new HashSet<Guid>();
            foreach (var draft in drafts)
            {
                var path = $"{draft.Kind.Key}[{draft.Index}].{draft.Kind.TargetField}";
                if (draft.TargetId == Guid.Empty || !exists(draft.TargetId))
                {
                    return AppError.Validation(FieldError.Validation(path, "validation.reference_invalid"));
                }

                if (!seen.Add(draft.TargetId))
                {
                    return AppError.Validation(FieldError.Validation(path, "validation.duplicated"));
                }

                var (enabled, name) = enabledName(draft.TargetId);
                var unchanged = draft.Id is { } rowId && current.TryGetValue(rowId, out var original) && original == draft.TargetId;
                if (!enabled && !unchanged)
                {
                    return new AppError(CommonErrors.RecordDisabled, new Dictionary<string, object?>(StringComparer.Ordinal) { ["name"] = name });
                }
            }
        }

        return Result.Ok();
    }

    /// <summary>按 <c>id</c> 对比后应用：删除未提交的行，修改保留的行，新增没有 <c>id</c> 的行。</summary>
    private static void Apply(
        IReadOnlyList<RowDraft> drafts, IReadOnlyList<IProcessRow> existing, Func<Guid, JsonObject, IProcessRow> create, Action<IProcessRow> add, Action<IProcessRow> remove)
    {
        var keep = drafts.Where(draft => draft.Id is not null).Select(draft => draft.Id!.Value).ToHashSet();
        foreach (var removed in existing.Where(row => !keep.Contains(row.Id)))
        {
            remove(removed);
        }

        var byId = existing.ToDictionary(row => row.Id);
        foreach (var draft in drafts)
        {
            if (draft.Id is { } rowId && byId.TryGetValue(rowId, out var row))
            {
                row.Change(draft.TargetId, draft.Ext);
            }
            else
            {
                add(create(draft.TargetId, draft.Ext));
            }
        }
    }

    private async Task<RecordData> ToRecordAsync(Process process, ProcessFieldSets fields, CancellationToken cancellationToken)
    {
        var users = await repository.FindUsersAsync([.. process.ReportUsers.Select(row => row.UserId).Distinct()], cancellationToken).ConfigureAwait(false);
        var defects = await repository.FindDefectItemsAsync([.. process.DefectItems.Select(row => row.DefectItemId).Distinct()], cancellationToken).ConfigureAwait(false);

        var values = new Dictionary<string, JsonElement>(StringComparer.Ordinal);
        AddIfVisible(ProcessFields.Code, process.Code);
        AddIfVisible(ProcessFields.Name, process.Name);
        AddIfVisible(ProcessFields.ProcessingType, process.ProcessingType);
        AddIfVisible(ProcessFields.Status, process.Status);
        values[ExtensionValues.ValuesKey] = JsonSerializer.SerializeToElement(ExtensionValues.Visible(process.Ext, fields.Header));

        var display = new Dictionary<string, IReadOnlyDictionary<string, IReadOnlyDictionary<string, JsonElement>>>(StringComparer.Ordinal);
        var attrs = new Dictionary<string, IReadOnlyDictionary<string, IReadOnlyDictionary<string, IReadOnlyDictionary<string, JsonElement>>>>(StringComparer.Ordinal);

        var userRows = await BuildRowsAsync(
            process.ReportUsers.OrderBy(row => row.Id), _reportUsers, fields.ReportUser, row => users.TryGetValue(row.TargetId, out var user) ? (user.Name, user.IsEnabled) : null, display, attrs, cancellationToken).ConfigureAwait(false);
        var defectRows = await BuildRowsAsync(
            process.DefectItems.OrderBy(row => row.Id), _defectItems, fields.DefectItem, row => defects.TryGetValue(row.TargetId, out var item) ? ($"{item.Code} {item.Name}", item.IsEnabled) : null, display, attrs, cancellationToken).ConfigureAwait(false);
        values[ProcessFields.ReportUsers] = JsonSerializer.SerializeToElement(userRows);
        values[ProcessFields.DefectItems] = JsonSerializer.SerializeToElement(defectRows);

        var headerDisplay = new Dictionary<string, JsonElement>(StringComparer.Ordinal);
        foreach (var (key, name) in await ReferenceExistence.DisplayAsync(referenceResolvers, fields.Header, process.Ext, cancellationToken).ConfigureAwait(false))
        {
            headerDisplay[key] = name;
        }

        return new RecordData
        {
            Id = process.Id,
            Version = process.Version,
            Values = values,
            Display = headerDisplay.Count == 0 ? null : headerDisplay,
            DetailDisplay = display.Count == 0 ? null : display,
            DetailAttrs = attrs.Count == 0 ? null : attrs,
        };

        void AddIfVisible(string key, object? value)
        {
            if (fields.Header.Fields.Any(field => field.Key == key))
            {
                values[key] = JsonSerializer.SerializeToElement(value);
            }
        }
    }

    /// <summary>子表的行值，并填充行的显示名（<c>detailDisplay</c>）与 <c>isEnabled</c>（<c>detailAttrs</c>，前端据此标注「已停用」）。</summary>
    private async Task<List<Dictionary<string, JsonElement>>> BuildRowsAsync(
        IEnumerable<IProcessRow> rows,
        RowKind kind,
        ObjectFieldSet rowFields,
        Func<IProcessRow, (string Label, bool IsEnabled)?> describe,
        Dictionary<string, IReadOnlyDictionary<string, IReadOnlyDictionary<string, JsonElement>>> display,
        Dictionary<string, IReadOnlyDictionary<string, IReadOnlyDictionary<string, IReadOnlyDictionary<string, JsonElement>>>> attrs,
        CancellationToken cancellationToken)
    {
        var result = new List<Dictionary<string, JsonElement>>();
        var rowDisplay = new Dictionary<string, IReadOnlyDictionary<string, JsonElement>>(StringComparer.Ordinal);
        var rowAttrs = new Dictionary<string, IReadOnlyDictionary<string, IReadOnlyDictionary<string, JsonElement>>>(StringComparer.Ordinal);
        foreach (var row in rows)
        {
            result.Add(RowValues(row, kind, rowFields));
            result[^1]["id"] = JsonSerializer.SerializeToElement(row.Id);

            var key = row.Id.ToString("D");
            var labels = new Dictionary<string, JsonElement>(StringComparer.Ordinal);
            foreach (var (extKey, name) in await ReferenceExistence.DisplayAsync(referenceResolvers, rowFields, row.Ext, cancellationToken).ConfigureAwait(false))
            {
                labels[extKey] = name;
            }

            if (describe(row) is var (label, isEnabled) && rowFields.Fields.Any(field => field.Key == kind.TargetField))
            {
                labels[kind.TargetField] = JsonSerializer.SerializeToElement(label);
                rowAttrs[key] = new Dictionary<string, IReadOnlyDictionary<string, JsonElement>>(StringComparer.Ordinal)
                {
                    [kind.TargetField] = new Dictionary<string, JsonElement>(StringComparer.Ordinal) { ["isEnabled"] = JsonSerializer.SerializeToElement(isEnabled) },
                };
            }

            if (labels.Count > 0)
            {
                rowDisplay[key] = labels;
            }
        }

        if (rowDisplay.Count > 0)
        {
            display[kind.Key] = rowDisplay;
        }

        if (rowAttrs.Count > 0)
        {
            attrs[kind.Key] = rowAttrs;
        }

        return result;
    }

    private static Dictionary<string, JsonElement> RowValues(IProcessRow row, RowKind kind, ObjectFieldSet rowFields)
    {
        var values = new Dictionary<string, JsonElement>(StringComparer.Ordinal);
        if (rowFields.Fields.Any(field => field.Key == kind.TargetField))
        {
            values[kind.TargetField] = JsonSerializer.SerializeToElement(row.TargetId);
        }

        values[ExtensionValues.ValuesKey] = JsonSerializer.SerializeToElement(ExtensionValues.Visible(row.Ext, rowFields));
        return values;
    }

    private static Dictionary<string, IReadOnlyList<KeyValuePair<Guid, IReadOnlyDictionary<string, JsonElement>>>> PreviousRows(Process process, ProcessFieldSets fields) =>
        new(StringComparer.Ordinal)
        {
            [ProcessFields.ReportUsers] =
            [
                .. process.ReportUsers.OrderBy(row => row.Id)
                    .Select(row => new KeyValuePair<Guid, IReadOnlyDictionary<string, JsonElement>>(row.Id, RowValues(row, _reportUsers, fields.ReportUser))),
            ],
            [ProcessFields.DefectItems] =
            [
                .. process.DefectItems.OrderBy(row => row.Id)
                    .Select(row => new KeyValuePair<Guid, IReadOnlyDictionary<string, JsonElement>>(row.Id, RowValues(row, _defectItems, fields.DefectItem))),
            ],
        };

    private static HeaderInput ReadHeader(SaveRecordRequest request, out AppError? invalid)
    {
        AppError? problem = null;
        var input = new HeaderInput(Text(ProcessFields.Code), Text(ProcessFields.Name), Text(ProcessFields.ProcessingType), Text(ProcessFields.Status));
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

    private static AppError CodeDuplicated(string code) =>
        new(CommonErrors.CodeDuplicated, new Dictionary<string, object?>(StringComparer.Ordinal) { ["code"] = code });

    private static AppError ReferenceInvalid() =>
        AppError.Validation(FieldError.Validation(ProcessFields.ReportUsers, "validation.reference_invalid"));

    private async Task<ProcessFieldSets> GetFieldsAsync(CancellationToken cancellationToken) => new(
        await GetObjectFieldsAsync(ProcessObject.Code, cancellationToken).ConfigureAwait(false),
        await GetObjectFieldsAsync(ProcessReportUserObject.Code, cancellationToken).ConfigureAwait(false),
        await GetObjectFieldsAsync(ProcessDefectItemObject.Code, cancellationToken).ConfigureAwait(false));

    private async Task<ObjectFieldSet> GetObjectFieldsAsync(string objectCode, CancellationToken cancellationToken)
    {
        var fields = await fieldProvider.GetAsync(objectCode, cancellationToken).ConfigureAwait(false)
            ?? throw new InvalidOperationException($"业务对象 {objectCode} 未登记到元数据内核。");
        return fields.Apply(await fieldAccess.GetAsync(objectCode, cancellationToken).ConfigureAwait(false));
    }

    private async Task<FormSchema> BuildSchemaAsync(FormMode mode, CancellationToken cancellationToken) =>
        await ObjectFormSchema.BuildAsync(ProcessObject.Code, mode, registry, fieldProvider, fieldAccess, formLayouts, cancellationToken).ConfigureAwait(false)
            ?? throw new InvalidOperationException($"业务对象 {ProcessObject.Code} 未登记到元数据内核。");

    private AppError? RequireUser() =>
        tenantContext.IsResolved && tenantContext.UserId is not null ? null : new AppError(AuthErrors.SessionExpired);

    private sealed record HeaderInput(string? Code, string? Name, string? ProcessingType, string? Status);

    private sealed record ProcessFieldSets(ObjectFieldSet Header, ObjectFieldSet ReportUser, ObjectFieldSet DefectItem);

    private sealed record RowKind(string Key, string TargetField, string ObjectCode);

    private sealed record RowDraft(int Index, Guid? Id, Guid TargetId, JsonObject Ext, RowKind Kind);
}
