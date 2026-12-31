using System.Data;
using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using BuildingBlocks.Errors;
using Dapper;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using NpgsqlTypes;
using Platform.Kernel.Attachments;
using Platform.Kernel.Data;
using Platform.Kernel.Errors;
using Platform.Kernel.Forms;
using Platform.Kernel.Lists;
using Platform.Kernel.MultiTenancy;
using Platform.Kernel.Permissions;
using Platform.Kernel.Schemas;

namespace Platform.Kernel.Metadata.Lists;

/// <summary>
/// 内核动态列表（BE-010，ADR 0015）：列表 Schema 来自 <see cref="IObjectFieldProvider"/>，查询用 Dapper 在对象所属模块的
/// <see cref="TenantDbContext"/> 的连接与事务上执行（事务开始时由数据层设置 RLS 变量，这里不碰租户变量、不写 <c>tenant_id</c> 条件）。
/// </summary>
internal sealed class DynamicListService(
    IObjectFieldProvider fieldProvider,
    IFieldAccessProvider fieldAccess,
    IBusinessObjectRegistry registry,
    ITenantContext tenantContext,
    ListTotalCache totalCache,
    IServiceProvider services) : IDynamicListService, IListSchemaProvider, IListRowSource
{
    /// <inheritdoc/>
    async Task<ListSchema?> IListSchemaProvider.GetAsync(string objectCode, CancellationToken cancellationToken)
    {
        var schema = await GetSchemaAsync(objectCode, cancellationToken).ConfigureAwait(false);
        return schema.IsSuccess ? schema.Value : null;
    }

    /// <inheritdoc/>
    /// <remarks>
    /// 在对象所属模块的租户事务内读完全部行后再逐行返回（事务不跨越调用方的枚举）。同步导出最多读 <c>syncMaxRows + 1</c> 行，
    /// 内存可控；异步导出（任务中心）若需流式读取，再改为在事务内 <c>QueryUnbufferedAsync</c>（ADR 0016）。
    /// </remarks>
    public async IAsyncEnumerable<RecordData> ReadAsync(
        ListRowQuery query, [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);
        if (!tenantContext.IsResolved)
        {
            throw new InvalidOperationException("租户未确定，不能读取列表行。");
        }

        var schema = query.Schema;
        if (registry.Find(schema.ObjectCode) is not { } businessObject
            || await GetAccessibleFieldsAsync(schema.ObjectCode, cancellationToken).ConfigureAwait(false) is not { } fieldSet)
        {
            yield break;
        }

        var sql = ListQuerySqlBuilder.BuildRows(
            businessObject.TableName, schema, query.Filters, query.Sort, query.Limit, ListQuerySqlBuilder.NeverEmptyFields(fieldSet),
            await VisibleIdsAsync(schema.ObjectCode, cancellationToken).ConfigureAwait(false));
        var db = ContextFor(businessObject.TableName);
        var rows = await db.ExecuteInTransactionAsync(
            async token =>
            {
                var connection = db.Database.GetDbConnection();
                var transaction = db.Database.CurrentTransaction?.GetDbTransaction()
                    ?? throw new InvalidOperationException("动态列表查询必须在事务内执行（RLS）。");
                var result = await connection.QueryAsync(
                    new CommandDefinition(sql.PageSql, ToDapper(sql.Parameters), transaction, cancellationToken: token)).ConfigureAwait(false);
                return result.Cast<IDictionary<string, object?>>().ToList();
            },
            cancellationToken).ConfigureAwait(false);

        var listed = new HashSet<string>(schema.Fields.Select(field => field.Key), StringComparer.Ordinal);
        var visibleFields = fieldSet with { Fields = [.. fieldSet.Fields.Where(field => listed.Contains(field.Key))] };
        var records = await AttachDisplayAsync([.. rows.Select(row => ToRecord(row, sql, visibleFields))], visibleFields, cancellationToken).ConfigureAwait(false);
        foreach (var record in records)
        {
            yield return record;
        }
    }

    /// <summary>对象登记了数据范围（<see cref="IListRowScope"/>）时当前用户可见的行 ID；没有登记或不受限返回 <see langword="null"/>。</summary>
    private async Task<IReadOnlySet<Guid>?> VisibleIdsAsync(string objectCode, CancellationToken cancellationToken)
    {
        var scope = services.GetServices<IListRowScope>().FirstOrDefault(item => item.ObjectCode == objectCode);
        return scope is null ? null : await scope.GetVisibleIdsAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <summary>字段清单，已按当前用户的字段权限处理：隐藏的字段不能出现在列、筛选、排序与导出里（F-K07）。</summary>
    private async Task<ObjectFieldSet?> GetAccessibleFieldsAsync(string objectCode, CancellationToken cancellationToken)
    {
        var fieldSet = await fieldProvider.GetAsync(objectCode, cancellationToken).ConfigureAwait(false);
        if (fieldSet is null)
        {
            return null;
        }

        if (registry.Find(objectCode) is { ListOnlyFields.Count: > 0 } definition)
        {
            var extra = definition.ListOnlyFields.Select(field => BusinessObjectRegistry.ToObjectField(definition, field));
            fieldSet = fieldSet with { Fields = [.. fieldSet.Fields, .. extra] };
        }

        var access = await fieldAccess.GetAsync(objectCode, cancellationToken).ConfigureAwait(false);
        return fieldSet.Apply(access);
    }

    public async Task<Result<ListSchema>> GetSchemaAsync(string objectCode, CancellationToken cancellationToken)
    {
        if (!tenantContext.IsResolved)
        {
            return AuthErrors.SessionExpired;
        }

        var fieldSet = await GetAccessibleFieldsAsync(objectCode, cancellationToken).ConfigureAwait(false);
        return fieldSet is null ? AppError.NotFound($"业务对象 {objectCode} 未登记") : ListSchemaFactory.Create(fieldSet);
    }

    public async Task<Result<ListQueryResponse>> QueryAsync(string objectCode, ListQueryRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (!tenantContext.IsResolved)
        {
            return AuthErrors.SessionExpired;
        }

        if (registry.Find(objectCode) is not { } businessObject
            || await GetAccessibleFieldsAsync(objectCode, cancellationToken).ConfigureAwait(false) is not { } fieldSet)
        {
            return AppError.NotFound($"业务对象 {objectCode} 未登记");
        }

        var schema = ListSchemaFactory.Create(fieldSet);

        // 筛选字段白名单、运算符、值的形式、排序字段、分页范围（契约 §7.1：不符返回 400 common.request.invalid）
        var problems = SchemaChecker.CheckListQuery(schema, request);
        if (problems.Count > 0)
        {
            return new AppError(CommonErrors.RequestInvalid, detail: string.Join("; ", problems));
        }

        var sort = request.Sort is { Count: > 0 } requested ? requested : schema.DefaultSort ?? [];
        var page = request.Page ?? 1;
        var pageSize = request.PageSize ?? schema.DefaultPageSize;
        var sql = ListQuerySqlBuilder.Build(
            businessObject.TableName, schema, request, sort, page, pageSize, ListQuerySqlBuilder.NeverEmptyFields(fieldSet),
            await VisibleIdsAsync(objectCode, cancellationToken).ConfigureAwait(false));
        var offset = (long)(page - 1) * pageSize;
        var totalKey = ListTotalCache.KeyFor(tenantContext.TenantId!.Value, businessObject.TableName, sql);

        var db = ContextFor(businessObject.TableName);
        var (total, rows) = await db.ExecuteInTransactionAsync(
            async token =>
            {
                var connection = db.Database.GetDbConnection();
                var transaction = db.Database.CurrentTransaction?.GetDbTransaction()
                    ?? throw new InvalidOperationException("动态列表查询必须在事务内执行（RLS）。");
                var parameters = ToDapper(sql.Parameters);

                var items = (await connection.QueryAsync(
                    new CommandDefinition(sql.PageSql, parameters, transaction, cancellationToken: token)).ConfigureAwait(false))
                    .Cast<IDictionary<string, object?>>()
                    .ToList();
                if (TotalFromPage(offset, pageSize, items.Count) is { } fromPage)
                {
                    return (fromPage, items);
                }

                // 大列表的总数短时缓存（ADR 0093）：同租户、同筛选、同数据范围才会命中
                if (totalCache.TryGet(totalKey, out var cached))
                {
                    return (cached, items);
                }

                var count = await connection.ExecuteScalarAsync<long>(
                    new CommandDefinition(sql.CountSql, parameters, transaction, cancellationToken: token)).ConfigureAwait(false);
                totalCache.Set(totalKey, count);
                return (count, items);
            },
            cancellationToken).ConfigureAwait(false);

        // 记录数据只含列表 Schema 中的字段（契约 §6.1：不可见的字段不出现）
        var listed = new HashSet<string>(schema.Fields.Select(field => field.Key), StringComparer.Ordinal);
        var visibleFields = fieldSet with { Fields = [.. fieldSet.Fields.Where(field => listed.Contains(field.Key))] };

        var items = await AttachDisplayAsync([.. rows.Select(row => ToRecord(row, sql, visibleFields))], visibleFields, cancellationToken).ConfigureAwait(false);
        return new ListQueryResponse
        {
            Items = items,
            Total = total,
            Page = page,
            PageSize = pageSize,
        };
    }

    /// <summary>
    /// 给引用字段补显示名、给附件字段补文件名（契约 §6.1 <c>display</c>）：同一业务对象的 ID 合并成一次查询。没有登记解析器的引用对象不返回显示名。
    /// 在读取行的事务之外执行，解析器自己开事务。
    /// </summary>
    private async Task<List<RecordData>> AttachDisplayAsync(List<RecordData> records, ObjectFieldSet fields, CancellationToken cancellationToken)
    {
        if (records.Count == 0)
        {
            return records;
        }

        records = await AttachReferenceDisplayAsync(records, fields, cancellationToken).ConfigureAwait(false);
        return await AttachAttachmentDisplayAsync(records, fields, cancellationToken).ConfigureAwait(false);
    }

    private async Task<List<RecordData>> AttachAttachmentDisplayAsync(List<RecordData> records, ObjectFieldSet fields, CancellationToken cancellationToken)
    {
        var attachmentFields = fields.Fields.Where(field => field is { Type: FieldType.Attachment or FieldType.Image, Source: FieldSource.Custom }).ToList();
        if (attachmentFields.Count == 0 || services.GetService<IAttachmentService>() is not { } attachments)
        {
            return records;
        }

        var idsByRecord = records
            .Select(record => attachmentFields
                .Select(field => (field.Key, Ids: AttachmentIds(record, field.Key)))
                .Where(item => item.Ids.Count > 0)
                .ToList())
            .ToList();
        var all = idsByRecord.SelectMany(items => items).SelectMany(item => item.Ids).Distinct().ToList();
        if (all.Count == 0)
        {
            return records;
        }

        var infos = await attachments.GetInfosAsync(all, cancellationToken).ConfigureAwait(false);
        return [.. records.Select((record, index) =>
        {
            var display = record.Display is null ? new Dictionary<string, JsonElement>(StringComparer.Ordinal) : new Dictionary<string, JsonElement>(record.Display, StringComparer.Ordinal);
            foreach (var (key, ids) in idsByRecord[index])
            {
                var names = ids.Where(infos.ContainsKey).Select(id => infos[id].FileName).ToList();
                if (names.Count > 0)
                {
                    display[key] = JsonSerializer.SerializeToElement(names);
                }
            }

            return display.Count == 0 ? record : record with { Display = display };
        })];

        static List<Guid> AttachmentIds(RecordData record, string key) =>
            RecordValues.Get(record.Values, key) is { ValueKind: JsonValueKind.Array } array
                ? [.. array.EnumerateArray().Select(item => item.ValueKind == JsonValueKind.String && Guid.TryParse(item.GetString(), out var id) ? id : (Guid?)null).OfType<Guid>()]
                : [];
    }

    private async Task<List<RecordData>> AttachReferenceDisplayAsync(List<RecordData> records, ObjectFieldSet fields, CancellationToken cancellationToken)
    {
        var references = fields.Fields.Where(field => field.Type is FieldType.Reference or FieldType.MultiReference && field.Reference is not null).ToList();
        if (references.Count == 0)
        {
            return records;
        }

        var resolvers = services.GetServices<IReferenceDisplayResolver>().ToDictionary(resolver => resolver.ObjectCode, StringComparer.Ordinal);
        var names = new Dictionary<string, IReadOnlyDictionary<Guid, string>>(StringComparer.Ordinal);
        foreach (var group in references.GroupBy(field => field.Reference!.ObjectCode, StringComparer.Ordinal))
        {
            if (!resolvers.TryGetValue(group.Key, out var resolver))
            {
                continue;
            }

            var ids = records
                .SelectMany(record => group.SelectMany(field => IdsOf(record, field.Key)))
                .ToHashSet();
            if (ids.Count > 0)
            {
                names[group.Key] = await resolver.GetDisplayAsync(ids, cancellationToken).ConfigureAwait(false);
            }
        }

        return [.. records.Select(record =>
        {
            var display = new Dictionary<string, JsonElement>(StringComparer.Ordinal);
            foreach (var field in references)
            {
                if (!names.TryGetValue(field.Reference!.ObjectCode, out var map))
                {
                    continue;
                }

                if (field.Type == FieldType.MultiReference)
                {
                    var labels = IdsOf(record, field.Key).Select(id => map.TryGetValue(id, out var label) ? label : id.ToString("D")).ToList(); // 与值一一对应
                    if (labels.Count > 0)
                    {
                        display[field.Key] = JsonSerializer.SerializeToElement(labels);
                    }
                }
                else if (IdsOf(record, field.Key).FirstOrDefault() is { } id && id != Guid.Empty && map.TryGetValue(id, out var name))
                {
                    display[field.Key] = JsonSerializer.SerializeToElement(name);
                }
            }

            return display.Count == 0 ? record : record with { Display = display };
        })];

        static IEnumerable<Guid> IdsOf(RecordData record, string key) =>
            RecordValues.Get(record.Values, key) switch
            {
                { ValueKind: JsonValueKind.String } value when Guid.TryParse(value.GetString(), out var id) => [id],
                { ValueKind: JsonValueKind.Array } array => array.EnumerateArray()
                    .Select(item => item.ValueKind == JsonValueKind.String && Guid.TryParse(item.GetString(), out var id) ? id : (Guid?)null)
                    .OfType<Guid>(),
                _ => [],
            };
    }

    /// <summary>
    /// 能由本页直接得出的总数（ADR 0022）：本页不满且不是「超出范围的空页」时，总数 = 偏移 + 本页条数，省掉一次 <c>count(*)</c>。
    /// 这时总数来自同一条语句，反而比分两条语句计数更一致。其余情况返回 <see langword="null"/>，照常计数。
    /// </summary>
    internal static long? TotalFromPage(long offset, int pageSize, int rows) =>
        rows < pageSize && (rows > 0 || offset == 0) ? offset + rows : null;

    /// <summary>表所在 schema 的租户上下文（由 <c>AddTenantDbContext</c> 以 schema 为键登记）。</summary>
    private TenantDbContext ContextFor(string tableName)
    {
        var schema = tableName.Split('.')[0];
        return services.GetKeyedService<TenantDbContext>(schema)
            ?? throw new InvalidOperationException($"schema {schema} 没有注册租户上下文，无法查询 {tableName}。");
    }

    private static DynamicParameters ToDapper(IReadOnlyDictionary<string, SqlParameterValue> parameters)
    {
        var result = new DynamicParameters();
        foreach (var (name, parameter) in parameters)
        {
            result.Add(name, new TypedParameter(parameter.Value, parameter.Type));
        }

        return result;
    }

    private static RecordData ToRecord(IDictionary<string, object?> row, ListQuerySql sql, ObjectFieldSet visibleFields)
    {
        var values = new Dictionary<string, JsonElement>(StringComparer.Ordinal);
        foreach (var (alias, field) in sql.SystemColumns)
        {
            values[field.Key] = ToJson(field, row[alias]);
        }

        var stored = row[ListQuerySqlBuilder.ExtAlias] is string json && JsonNode.Parse(json) is JsonObject ext ? ext : [];
        values[ExtensionValues.ValuesKey] = JsonSerializer.SerializeToElement(ExtensionValues.Visible(stored, visibleFields));

        return new RecordData { Id = (Guid)row[ListQuerySqlBuilder.IdAlias]!, Values = values }; // 主键非空
    }

    /// <summary>预置字段列值 → 契约 §3.1 的 JSON 表示。</summary>
    private static JsonElement ToJson(ListFieldSchema field, object? value) => value switch
    {
        null or DBNull => JsonSerializer.SerializeToElement<object?>(null),
        decimal number => JsonSerializer.SerializeToElement(number.ToString("F" + (field.Scale ?? 6).ToString(CultureInfo.InvariantCulture), CultureInfo.InvariantCulture)),
        short or int or long => JsonSerializer.SerializeToElement(System.Convert.ToInt64(value, CultureInfo.InvariantCulture)),
        DateTime date when field.Type == FieldType.Date => JsonSerializer.SerializeToElement(date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)),
        DateOnly date => JsonSerializer.SerializeToElement(date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)),
        DateTime time => JsonSerializer.SerializeToElement(new DateTimeOffset(DateTime.SpecifyKind(time, DateTimeKind.Utc))),
        DateTimeOffset time => JsonSerializer.SerializeToElement(time),
        Guid id => JsonSerializer.SerializeToElement(id.ToString("D")),
        Guid[] ids => JsonSerializer.SerializeToElement(ids.Select(id => id.ToString("D")).ToArray()),
        _ => JsonSerializer.SerializeToElement(value, value.GetType()),
    };

    /// <summary>类型显式的 Npgsql 参数（数组、jsonb、日期等不依赖 Dapper 的类型推断）。</summary>
    private sealed class TypedParameter(object value, NpgsqlDbType type) : SqlMapper.ICustomQueryParameter
    {
        public void AddParameter(IDbCommand command, string name) =>
            command.Parameters.Add(new NpgsqlParameter(name, type) { Value = value });
    }
}
