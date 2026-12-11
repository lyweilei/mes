using BuildingBlocks.Errors;
using Dapper;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Platform.Kernel.Errors;
using Platform.Kernel.MultiTenancy;
using Platform.Kernel.Numbering.Persistence;

namespace Platform.Kernel.Numbering;

/// <summary>
/// 编码生成（F-K04）。流水计数在 <c>numbering_counter</c> 上做原子 upsert（<c>insert … on conflict do update … returning</c>），
/// 行锁只持有到这个短事务提交：并发请求串行取号、不会重号；本服务用自己的数据库连接，调用方事务回滚不会退号（号可能出现空洞，但不回收）。
/// </summary>
internal sealed class NumberingService(
    NumberingDbContext db,
    NumberingCatalog catalog,
    ITenantContext tenantContext,
    TimeProvider timeProvider) : INumberingService
{
    public async Task<Result<NumberingMode>> GetModeAsync(string objectCode, CancellationToken cancellationToken)
    {
        var rule = await LoadAsync(objectCode, cancellationToken).ConfigureAwait(false);
        return rule.IsFailure ? rule.Error : rule.Value.Mode;
    }

    public async Task<Result<string>> NextAsync(string objectCode, NumberingContext? context, CancellationToken cancellationToken)
    {
        var batch = await NextBatchAsync(objectCode, 1, context, cancellationToken).ConfigureAwait(false);
        return batch.IsFailure ? batch.Error : batch.Value[0];
    }

    public async Task<Result<IReadOnlyList<string>>> NextBatchAsync(string objectCode, int count, NumberingContext? context, CancellationToken cancellationToken)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(count, 1);

        var loaded = await LoadAsync(objectCode, cancellationToken).ConfigureAwait(false);
        if (loaded.IsFailure)
        {
            return loaded.Error;
        }

        var segments = loaded.Value.Segments;
        if (segments.Count == 0)
        {
            return new AppError(NumberingErrors.RuleMissing);
        }

        var date = context?.Date ?? NumberFormat.Today(timeProvider.GetUtcNow());
        var scope = NumberFormat.ScopeKey(segments, context, date);
        if (scope.IsFailure)
        {
            return scope.Error;
        }

        var serial = NumberFormat.SerialOf(segments);
        var start = NumberFormat.StartOf(serial);
        var max = NumberFormat.MaxSerial(serial.Length ?? 1);
        var last = await AllocateAsync(objectCode, scope.Value, start, count, cancellationToken).ConfigureAwait(false);
        if (last > max)
        {
            return new AppError(NumberingErrors.SerialExhausted, new Dictionary<string, object?>(StringComparer.Ordinal) { ["max"] = max });
        }

        var codes = new List<string>(count);
        for (var value = last - count + 1; value <= last; value++)
        {
            var rendered = NumberFormat.Render(segments, context, date, value);
            if (rendered.IsFailure)
            {
                return rendered.Error;
            }

            codes.Add(rendered.Value);
        }

        return Result.Ok<IReadOnlyList<string>>(codes);
    }

    public async Task<Result<string>> ResolveCodeAsync(string objectCode, string? submitted, NumberingContext? context, CancellationToken cancellationToken)
    {
        var loaded = await LoadAsync(objectCode, cancellationToken).ConfigureAwait(false);
        if (loaded.IsFailure)
        {
            return loaded.Error;
        }

        var hasSubmitted = !string.IsNullOrWhiteSpace(submitted);
        switch (loaded.Value.Mode)
        {
            case NumberingMode.Manual:
                return hasSubmitted ? submitted!.Trim() : new AppError(NumberingErrors.CodeRequired);
            case NumberingMode.AutoEditable when hasSubmitted:
                return submitted!.Trim();
            default:
                return await NextAsync(objectCode, context, cancellationToken).ConfigureAwait(false);
        }
    }

    /// <summary>当前生效的规则：租户配置优先，否则用对象声明的默认值。</summary>
    internal async Task<Result<EffectiveRule>> LoadAsync(string objectCode, CancellationToken cancellationToken)
    {
        if (!tenantContext.IsResolved)
        {
            return AuthErrors.SessionExpired;
        }

        if (catalog.Find(objectCode) is not { } definition)
        {
            return new AppError(NumberingErrors.ObjectUnknown);
        }

        var stored = await db.ExecuteInTransactionAsync(
            token => db.Rules.AsNoTracking().SingleOrDefaultAsync(rule => rule.ObjectCode == objectCode, token),
            cancellationToken).ConfigureAwait(false);
        return stored is null
            ? new EffectiveRule(definition, definition.DefaultMode, definition.DefaultSegments, null, false)
            : new EffectiveRule(definition, NumberingWire.ModeFromWire(stored.Mode) ?? definition.DefaultMode, NumberingWire.Deserialize(stored.Segments), stored, true);
    }

    private Task<long> AllocateAsync(string objectCode, string scopeKey, long start, int count, CancellationToken cancellationToken) =>
        db.ExecuteInTransactionAsync(
            async token =>
            {
                var connection = db.Database.GetDbConnection();
                var transaction = db.Database.CurrentTransaction?.GetDbTransaction()
                    ?? throw new InvalidOperationException("取号必须在事务内执行（RLS）。");
                return await connection.ExecuteScalarAsync<long>(new CommandDefinition(
                    """
                    insert into kernel.numbering_counter (tenant_id, object_code, scope_key, current_value)
                    values (@tenantId, @objectCode, @scopeKey, @start + @count - 1)
                    on conflict (tenant_id, object_code, scope_key)
                    do update set current_value = numbering_counter.current_value + @count
                    returning current_value
                    """,
                    new { tenantId = tenantContext.TenantId, objectCode, scopeKey, start, count },
                    transaction,
                    cancellationToken: token)).ConfigureAwait(false);
            },
            cancellationToken);
}

/// <summary>某对象当前生效的规则（<see cref="Stored"/> 为空表示用默认值）。</summary>
internal sealed record EffectiveRule(
    NumberingObjectDefinition Definition,
    NumberingMode Mode,
    IReadOnlyList<NumberingSegment> Segments,
    Domain.NumberingRule? Stored,
    bool IsConfigured);

/// <summary>全部模块声明的编码对象。</summary>
internal sealed class NumberingCatalog(Modularity.AppModuleCatalog modules)
{
    private readonly Dictionary<string, NumberingObjectDefinition> _items = modules.Modules
        .SelectMany(module => module.NumberingObjects)
        .ToDictionary(item => item.ObjectCode, StringComparer.Ordinal);

    public IReadOnlyCollection<NumberingObjectDefinition> Items => _items.Values;

    public NumberingObjectDefinition? Find(string objectCode) => _items.GetValueOrDefault(objectCode);
}
