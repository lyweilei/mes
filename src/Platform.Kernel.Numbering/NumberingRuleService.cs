using BuildingBlocks.Concurrency;
using BuildingBlocks.Errors;
using Dapper;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.Logging;
using Platform.Kernel.Errors;
using Platform.Kernel.MultiTenancy;
using Platform.Kernel.Numbering.Domain;
using Platform.Kernel.Numbering.Persistence;

namespace Platform.Kernel.Numbering;

/// <summary>编码规则配置用例（F-K04）：读取各对象的规则、保存规则、预览。每次保存写一条结构化日志（BE-108 后改为操作日志）。</summary>
internal sealed partial class NumberingRuleService(
    NumberingDbContext db,
    NumberingService numbering,
    NumberingCatalog catalog,
    ITenantContext tenantContext,
    TimeProvider timeProvider,
    ILogger<NumberingRuleService> logger)
{
    public async Task<Result<IReadOnlyList<NumberingObjectDto>>> ListAsync(CancellationToken cancellationToken)
    {
        if (!tenantContext.IsResolved)
        {
            return AuthErrors.SessionExpired;
        }

        var stored = await db.ExecuteInTransactionAsync(
            token => db.Rules.AsNoTracking().ToListAsync(token), cancellationToken).ConfigureAwait(false);
        return Result.Ok<IReadOnlyList<NumberingObjectDto>>([.. catalog.Items.OrderBy(item => item.ObjectCode, StringComparer.Ordinal)
            .Select(item => ToDto(Effective(item, stored.Find(rule => rule.ObjectCode == item.ObjectCode))))]);
    }

    public async Task<Result<NumberingObjectDto>> GetAsync(string objectCode, CancellationToken cancellationToken)
    {
        var loaded = await numbering.LoadAsync(objectCode, cancellationToken).ConfigureAwait(false);
        return loaded.IsFailure ? loaded.Error : ToDto(loaded.Value);
    }

    public async Task<Result<NumberingObjectDto>> SaveAsync(string objectCode, SaveNumberingRuleRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (!tenantContext.IsResolved)
        {
            return AuthErrors.SessionExpired;
        }

        if (catalog.Find(objectCode) is not { } definition)
        {
            return new AppError(NumberingErrors.ObjectUnknown);
        }

        var errors = new List<FieldError>();
        var mode = NumberingWire.ModeFromWire(request.Mode);
        if (mode is null)
        {
            errors.Add(FieldError.Validation("mode", "validation.option_invalid"));
        }

        var segments = (request.Segments ?? []).Select(NumberingWire.FromDto).ToList();
        errors.AddRange(NumberFormat.Validate(segments, definition.CategoryKeys));
        if (errors.Count > 0)
        {
            return AppError.Validation(errors);
        }

        var json = NumberingWire.Serialize(segments);
        var wire = NumberingWire.ModeToWire(mode!.Value);
        try
        {
            return await db.ExecuteInTransactionAsync<Result<NumberingObjectDto>>(
                async token =>
                {
                    var rule = await db.Rules.SingleOrDefaultAsync(item => item.ObjectCode == objectCode, token).ConfigureAwait(false);
                    var now = timeProvider.GetUtcNow();
                    if (rule is null)
                    {
                        rule = NumberingRule.Create(objectCode, wire, json, now, tenantContext.UserId);
                        db.Rules.Add(rule);
                    }
                    else
                    {
                        if (request.Version is not { } version)
                        {
                            return AppError.Validation(FieldError.Validation("version", "validation.required"));
                        }

                        rule.Update(wire, json, now, tenantContext.UserId);
                        db.ExpectVersion(rule, version);
                    }

                    await db.SaveChangesAsync(token).ConfigureAwait(false);
                    LogSaved(logger, objectCode, wire, tenantContext.UserId);
                    return ToDto(new EffectiveRule(definition, mode.Value, segments, rule, true));
                },
                cancellationToken).ConfigureAwait(false);
        }
        catch (DbUpdateException) when (request.Version is null)
        {
            // 两人同时首次保存同一对象的规则：唯一索引兜底，后到者按并发冲突处理
            throw new ConcurrencyConflictException($"编码规则 {objectCode} 已被他人保存。");
        }
    }

    public async Task<Result<NumberingPreviewDto>> PreviewAsync(string objectCode, PreviewNumberingRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (!tenantContext.IsResolved)
        {
            return AuthErrors.SessionExpired;
        }

        if (catalog.Find(objectCode) is not { } definition)
        {
            return new AppError(NumberingErrors.ObjectUnknown);
        }

        var segments = (request.Segments ?? []).Select(NumberingWire.FromDto).ToList();
        var errors = NumberFormat.Validate(segments, definition.CategoryKeys);
        if (errors.Count > 0)
        {
            return AppError.Validation(errors);
        }

        var context = new NumberingContext { Categories = request.Categories, Date = request.Date };
        var date = context.Date ?? NumberFormat.Today(timeProvider.GetUtcNow());
        var scope = NumberFormat.ScopeKey(segments, context, date);
        if (scope.IsFailure)
        {
            return scope.Error;
        }

        var serial = NumberFormat.SerialOf(segments);
        var current = await db.ExecuteInTransactionAsync(
            token =>
            {
                var connection = db.Database.GetDbConnection();
                var transaction = db.Database.CurrentTransaction?.GetDbTransaction()
                    ?? throw new InvalidOperationException("预览必须在事务内执行（RLS）。");
                return connection.QuerySingleOrDefaultAsync<long?>(new CommandDefinition(
                    "select current_value from kernel.numbering_counter where tenant_id = @tenantId and object_code = @objectCode and scope_key = @scopeKey",
                    new { tenantId = tenantContext.TenantId, objectCode, scopeKey = scope.Value },
                    transaction,
                    cancellationToken: token));
            },
            cancellationToken).ConfigureAwait(false);

        var next = current is { } used ? used + 1 : NumberFormat.StartOf(serial);
        if (next > NumberFormat.MaxSerial(serial.Length ?? 1))
        {
            return new AppError(NumberingErrors.SerialExhausted, new Dictionary<string, object?>(StringComparer.Ordinal) { ["max"] = NumberFormat.MaxSerial(serial.Length ?? 1) });
        }

        var rendered = NumberFormat.Render(segments, context, date, next);
        return rendered.IsFailure ? rendered.Error : new NumberingPreviewDto { Code = rendered.Value };
    }

    private static EffectiveRule Effective(NumberingObjectDefinition definition, NumberingRule? stored) => stored is null
        ? new EffectiveRule(definition, definition.DefaultMode, definition.DefaultSegments, null, false)
        : new EffectiveRule(definition, NumberingWire.ModeFromWire(stored.Mode) ?? definition.DefaultMode, NumberingWire.Deserialize(stored.Segments), stored, true);

    private static NumberingObjectDto ToDto(EffectiveRule rule) => new()
    {
        ObjectCode = rule.Definition.ObjectCode,
        NameKey = rule.Definition.NameKey,
        CategoryKeys = rule.Definition.CategoryKeys,
        Mode = NumberingWire.ModeToWire(rule.Mode),
        Segments = [.. rule.Segments.Select(NumberingWire.ToDto)],
        IsConfigured = rule.IsConfigured,
        Version = rule.Stored is null ? null : rule.Stored.Version,
    };

    [LoggerMessage(Level = LogLevel.Information, Message = "编码规则变更：对象 {ObjectCode}，编码方式 {Mode}，操作人 {UserId}")]
    private static partial void LogSaved(ILogger logger, string objectCode, string mode, Guid? userId);
}
