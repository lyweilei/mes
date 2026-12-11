using System.Reflection;
using System.Text.Json;
using System.Text.Json.Nodes;
using BuildingBlocks.Auditing;
using BuildingBlocks.Metadata;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Platform.Kernel.Auditing;

namespace Platform.Kernel.Data;

/// <summary>
/// 统一操作日志拦截器（F-K10，ADR 0033）：保存前遍历带 <see cref="AuditedAttribute"/> 的实体，新增 / 修改 / 删除各记一条，
/// 修改只记真正变化的字段的前后值；自定义字段（<c>ext</c>）逐键比对，字段键 <c>ext.{编码}</c>。
/// 日志与业务写入在同一事务里（保存必须在事务内，与 <see cref="TenantCommandInterceptor"/> 的要求一致）。
/// </summary>
internal sealed class AuditSaveChangesInterceptor(TimeProvider timeProvider) : SaveChangesInterceptor
{
    /// <summary>不记录的属性：租户、乐观并发版本、创建 / 修改的时间与人（日志本身已有时间与操作人）。</summary>
    private static readonly HashSet<string> _ignored = new(StringComparer.Ordinal)
    {
        "TenantId", "Version", "CreatedAt", "CreatedBy", "UpdatedAt", "UpdatedBy",
    };

    private static readonly JsonSerializerOptions _json = new(JsonSerializerDefaults.Web);

    public override InterceptionResult<int> SavingChanges(DbContextEventData eventData, InterceptionResult<int> result)
    {
        ArgumentNullException.ThrowIfNull(eventData);
        Write(eventData.Context);
        return result;
    }

    public override async ValueTask<InterceptionResult<int>> SavingChangesAsync(
        DbContextEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(eventData);
        await WriteAsync(eventData.Context, cancellationToken).ConfigureAwait(false);
        return result;
    }

    private void Write(DbContext? context)
    {
        if (Collect(context) is not { } batch)
        {
            return;
        }

        foreach (var log in batch.Logs)
        {
            AuditWriter.Insert(batch.Context, batch.TenantId, batch.UserId, log, batch.Now);
        }
    }

    private async Task WriteAsync(DbContext? context, CancellationToken cancellationToken)
    {
        if (Collect(context) is not { } batch)
        {
            return;
        }

        foreach (var log in batch.Logs)
        {
            await AuditWriter.InsertAsync(batch.Context, batch.TenantId, batch.UserId, log, batch.Now, cancellationToken).ConfigureAwait(false);
        }
    }

    /// <summary>收集本次保存要写的日志；没有被审计的变更时返回 <see langword="null"/>。</summary>
    private Batch? Collect(DbContext? context)
    {
        if (context is not TenantDbContext tenantDbContext)
        {
            return null;
        }

        var logs = context.ChangeTracker.Entries()
            .Where(entry => entry.State is EntityState.Added or EntityState.Modified or EntityState.Deleted)
            .Select(entry => (Entry: entry, Audited: entry.Metadata.ClrType.GetCustomAttribute<AuditedAttribute>()))
            .Where(item => item.Audited is not null)
            .Select(item => Build(item.Entry, item.Audited!))
            .OfType<AuditEntry>()
            .ToList();
        if (logs.Count == 0)
        {
            return null;
        }

        var tenantId = tenantDbContext.TenantContext.TenantId
            ?? throw new InvalidOperationException("没有租户上下文，不能写操作日志。");
        return new Batch(context, tenantId, tenantDbContext.TenantContext.UserId, timeProvider.GetUtcNow(), logs);
    }

    private sealed record Batch(DbContext Context, Guid TenantId, Guid? UserId, DateTimeOffset Now, List<AuditEntry> Logs);

    private static AuditEntry? Build(EntityEntry entry, AuditedAttribute audited)
    {
        var action = entry.State switch
        {
            EntityState.Added => AuditActions.Create,
            EntityState.Deleted => AuditActions.Delete,
            _ => AuditActions.Update,
        };

        var changes = new List<FieldChange>();
        foreach (var property in entry.Properties)
        {
            var name = property.Metadata.Name;
            if (_ignored.Contains(name) || property.Metadata.IsPrimaryKey() || name == nameof(IExtensible.Ext))
            {
                continue;
            }

            if (entry.State == EntityState.Modified && !property.IsModified)
            {
                continue;
            }

            var oldValue = entry.State == EntityState.Added ? null : property.OriginalValue;
            var newValue = entry.State == EntityState.Deleted ? null : property.CurrentValue;
            if (entry.State == EntityState.Modified && Equals(oldValue, newValue))
            {
                continue;
            }

            changes.Add(new FieldChange { Field = JsonNamingPolicy.CamelCase.ConvertName(name), Old = ToElement(oldValue), New = ToElement(newValue) });
        }

        if (entry.Entity is IExtensible && entry.Property(nameof(IExtensible.Ext)) is { } ext)
        {
            AddExtensionChanges(
                changes,
                entry.State == EntityState.Added ? null : ext.OriginalValue as JsonObject,
                entry.State == EntityState.Deleted ? null : ext.CurrentValue as JsonObject);
        }

        // 修改但没有可记录的变化（只动了时间 / 版本）不记
        if (entry.State == EntityState.Modified && changes.Count == 0)
        {
            return null;
        }

        return new AuditEntry
        {
            Category = audited.Category,
            Action = action,
            ObjectCode = audited.ObjectCode,
            RecordId = entry.Property("Id").CurrentValue as Guid?,
            RecordLabel = audited.LabelProperty is { } label ? entry.Property(label).CurrentValue?.ToString() : null,
            Changes = changes,
        };
    }

    private static void AddExtensionChanges(List<FieldChange> changes, JsonObject? before, JsonObject? after)
    {
        foreach (var key in (before?.Select(pair => pair.Key) ?? []).Concat(after?.Select(pair => pair.Key) ?? []).Distinct(StringComparer.Ordinal))
        {
            var oldNode = before?[key];
            var newNode = after?[key];
            if (JsonNode.DeepEquals(oldNode, newNode))
            {
                continue;
            }

            changes.Add(new FieldChange { Field = "ext." + key, Old = oldNode is null ? null : JsonSerializer.SerializeToElement(oldNode), New = newNode is null ? null : JsonSerializer.SerializeToElement(newNode) });
        }
    }

    private static JsonElement? ToElement(object? value) => value switch
    {
        null => null,
        Enum enumeration => JsonSerializer.SerializeToElement(JsonNamingPolicy.SnakeCaseLower.ConvertName(enumeration.ToString()), _json),
        _ => JsonSerializer.SerializeToElement(value, value.GetType(), _json),
    };
}
