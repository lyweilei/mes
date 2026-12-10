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
using Platform.Kernel.Data;
using Platform.Kernel.Errors;
using Platform.Kernel.MultiTenancy;
using Platform.Kernel.Schemas;

namespace Platform.Kernel.Metadata.Lists;

/// <summary>
/// 内核动态列表（BE-010，ADR 0015）：列表 Schema 来自 <see cref="IObjectFieldProvider"/>，查询用 Dapper 在对象所属模块的
/// <see cref="TenantDbContext"/> 的连接与事务上执行（事务开始时由数据层设置 RLS 变量，这里不碰租户变量、不写 <c>tenant_id</c> 条件）。
/// </summary>
internal sealed class DynamicListService(
    IObjectFieldProvider fieldProvider,
    IBusinessObjectRegistry registry,
    ITenantContext tenantContext,
    IServiceProvider services) : IDynamicListService
{
    public async Task<Result<ListSchema>> GetSchemaAsync(string objectCode, CancellationToken cancellationToken)
    {
        if (!tenantContext.IsResolved)
        {
            return AuthErrors.SessionExpired;
        }

        var fieldSet = await fieldProvider.GetAsync(objectCode, cancellationToken).ConfigureAwait(false);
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
            || await fieldProvider.GetAsync(objectCode, cancellationToken).ConfigureAwait(false) is not { } fieldSet)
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
        var sql = ListQuerySqlBuilder.Build(businessObject.TableName, schema, request, sort, page, pageSize);

        var db = ContextFor(businessObject.TableName);
        var (total, rows) = await db.ExecuteInTransactionAsync(
            async token =>
            {
                var connection = db.Database.GetDbConnection();
                var transaction = db.Database.CurrentTransaction?.GetDbTransaction()
                    ?? throw new InvalidOperationException("动态列表查询必须在事务内执行（RLS）。");
                var parameters = ToDapper(sql.Parameters);

                var count = await connection.ExecuteScalarAsync<long>(
                    new CommandDefinition(sql.CountSql, parameters, transaction, cancellationToken: token)).ConfigureAwait(false);
                var page = await connection.QueryAsync(
                    new CommandDefinition(sql.PageSql, parameters, transaction, cancellationToken: token)).ConfigureAwait(false);
                return (count, page.Cast<IDictionary<string, object?>>().ToList());
            },
            cancellationToken).ConfigureAwait(false);

        // 记录数据只含列表 Schema 中的字段（契约 §6.1：不可见的字段不出现）
        var listed = new HashSet<string>(schema.Fields.Select(field => field.Key), StringComparer.Ordinal);
        var visibleFields = fieldSet with { Fields = [.. fieldSet.Fields.Where(field => listed.Contains(field.Key))] };

        return new ListQueryResponse
        {
            Items = [.. rows.Select(row => ToRecord(row, sql, visibleFields))],
            Total = total,
            Page = page,
            PageSize = pageSize,
        };
    }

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
