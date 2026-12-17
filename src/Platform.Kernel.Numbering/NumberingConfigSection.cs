using System.Text.Json;
using System.Text.Json.Nodes;
using BuildingBlocks.Errors;
using Microsoft.EntityFrameworkCore;
using Platform.Kernel.ConfigPackages;
using Platform.Kernel.Numbering.Domain;
using Platform.Kernel.Numbering.Persistence;

namespace Platform.Kernel.Numbering;

/// <summary>配置包的「编码规则」分区（BE-406）：每个已配置的对象一条（编码方式 + 段）；流水号计数器是业务数据，不导出。</summary>
internal sealed class NumberingConfigSection(NumberingDbContext db, NumberingCatalog catalog) : IConfigPackageSection
{
    public string Code => ConfigSections.Numbering;

    public int Order => 40;

    public string? IdentityOf(JsonObject content) => content["objectCode"]?.GetValue<string>();

    public async Task<IReadOnlyList<ConfigItem>> ExportAsync(CancellationToken cancellationToken)
    {
        var rules = await db.ExecuteInTransactionAsync(token => db.Rules.AsNoTracking().ToListAsync(token), cancellationToken).ConfigureAwait(false);
        return [.. rules.OrderBy(rule => rule.ObjectCode, StringComparer.Ordinal).Select(rule => new ConfigItem(
            rule.ObjectCode,
            rule.ObjectCode,
            new JsonObject
            {
                ["objectCode"] = rule.ObjectCode,
                ["mode"] = rule.Mode,
                ["segments"] = JsonNode.Parse(rule.Segments),
            }))];
    }

    public async Task<Result<ConfigApplyOutcome>> ApplyAsync(IReadOnlyList<ConfigItem> items, ConfigApplyContext context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(items);
        ArgumentNullException.ThrowIfNull(context);

        // 先全部校验，再一次性写入：任何一项不合法则整个分区不写
        var prepared = new List<(string ObjectCode, string Mode, string Json)>();
        var warnings = new List<ConfigApplyWarning>();
        foreach (var item in items)
        {
            var objectCode = item.Content["objectCode"]?.GetValue<string>() ?? item.Key;
            if (catalog.Find(objectCode) is not { } definition)
            {
                // 目标环境没有这个对象（模块未装配）：跳过并提示
                warnings.Add(new ConfigApplyWarning(item.Key, "ui.ops.config_package.warning.object_unknown"));
                continue;
            }

            var mode = NumberingWire.ModeFromWire(item.Content["mode"]?.GetValue<string>());
            if (mode is null)
            {
                return AppError.Validation(FieldError.Validation($"{item.Key}.mode", "validation.option_invalid"));
            }

            IReadOnlyList<NumberingSegment> segments;
            try
            {
                segments = NumberingWire.Deserialize(item.Content["segments"]?.ToJsonString() ?? "[]");
            }
            catch (JsonException)
            {
                return AppError.Validation(FieldError.Validation($"{item.Key}.segments", "validation.option_invalid"));
            }

            var errors = NumberFormat.Validate(segments, definition.CategoryKeys);
            if (errors.Count > 0)
            {
                return AppError.Validation(errors);
            }

            prepared.Add((objectCode, NumberingWire.ModeToWire(mode.Value), NumberingWire.Serialize(segments)));
        }

        return await db.ExecuteInTransactionAsync(
            async token =>
            {
                int created = 0, updated = 0;
                var existing = await db.Rules.ToListAsync(token).ConfigureAwait(false);
                foreach (var (objectCode, mode, json) in prepared)
                {
                    if (existing.Find(rule => rule.ObjectCode == objectCode) is { } rule)
                    {
                        rule.Update(mode, json, context.Now, context.ActorId == Guid.Empty ? null : context.ActorId);
                        updated++;
                    }
                    else
                    {
                        db.Rules.Add(NumberingRule.Create(objectCode, mode, json, context.Now, context.ActorId == Guid.Empty ? null : context.ActorId));
                        created++;
                    }
                }

                await db.SaveChangesAsync(token).ConfigureAwait(false);
                return Result.Ok(new ConfigApplyOutcome(created, updated, warnings));
            },
            cancellationToken).ConfigureAwait(false);
    }
}
