using System.Text.Json;
using System.Text.Json.Nodes;
using BuildingBlocks.Metadata;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;

namespace Platform.Kernel.Data;

/// <summary>
/// 可扩展业务对象的 <c>ext</c> 列约定（docs/standards/06 §4 §6，ADR 0009）：实现 <see cref="IExtensible"/> 的租户实体自动映射为
/// <c>ext jsonb NOT NULL DEFAULT '{}'</c>，并建 GIN 索引 <c>gx_&lt;表&gt;_ext</c>。由 <see cref="TenantDbContext"/> 建模时调用，模块不手写。
/// </summary>
public static class ExtensionColumn
{
    /// <summary>列名。</summary>
    public const string ColumnName = "ext";

    /// <summary>列类型。</summary>
    public const string ColumnType = "jsonb";

    /// <summary>GIN 索引名：<c>gx_&lt;表&gt;_ext</c>。</summary>
    public static string GinIndexName(string tableName)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(tableName);
        return $"gx_{tableName}_{ColumnName}";
    }

    /// <summary>把 <see cref="JsonObject"/> 作为 jsonb 标量（建模前约定）。</summary>
    internal static void ConfigureConventions(ModelConfigurationBuilder configurationBuilder) =>
        configurationBuilder.Properties<JsonObject>()
            .HaveColumnType(ColumnType)
            .HaveConversion<JsonObjectConverter, JsonObjectComparer>();

    internal static void Configure(EntityTypeBuilder entity, string tableName)
    {
        entity.Property(nameof(IExtensible.Ext))
            .HasColumnName(ColumnName)
            .HasDefaultValueSql("'{}'::jsonb")
            .IsRequired();

        entity.HasIndex(nameof(IExtensible.Ext))
            .HasDatabaseName(GinIndexName(tableName))
            .HasMethod("gin");
    }

    internal static string Serialize(JsonObject value) => value.ToJsonString((JsonSerializerOptions?)null);

    internal static JsonObject Parse(string json) =>
        JsonNode.Parse(json) as JsonObject ?? throw new InvalidOperationException("ext 列的值必须是 JSON 对象。");

    /// <summary><see cref="JsonObject"/> ↔ jsonb 文本。</summary>
    internal sealed class JsonObjectConverter() : ValueConverter<JsonObject, string>(value => Serialize(value), json => Parse(json));

    /// <summary>按 JSON 内容比较；快照为深拷贝，原地修改 <see cref="JsonObject"/> 也能被变更跟踪发现。</summary>
    internal sealed class JsonObjectComparer() : ValueComparer<JsonObject>(
        (left, right) => JsonNode.DeepEquals(left, right),
        value => Serialize(value).GetHashCode(StringComparison.Ordinal),
        value => Parse(Serialize(value)));
}
