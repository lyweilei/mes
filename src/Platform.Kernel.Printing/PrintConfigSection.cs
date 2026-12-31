using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using BuildingBlocks.Errors;
using Microsoft.EntityFrameworkCore;
using Platform.Kernel.ConfigPackages;
using Platform.Kernel.Printing.Domain;
using Platform.Kernel.Printing.Persistence;

using FieldError = BuildingBlocks.Errors.FieldError;

namespace Platform.Kernel.Printing;

/// <summary>配置包的「打印模板」分区（BE-406）：每套模板一条（名称、是否默认、版面）；内容按目标环境的打印对象声明重新校验。</summary>
internal sealed class PrintConfigSection(PrintDbContext db, PrintCatalog catalog) : IConfigPackageSection
{
    private static readonly JsonSerializerOptions _json = new(JsonSerializerDefaults.Web) { DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull };

    public string Code => ConfigSections.Print;

    public int Order => 70;

    public string? IdentityOf(JsonObject content) => content["objectCode"]?.GetValue<string>() is { } objectCode && content["name"]?.GetValue<string>() is { } name ? $"{objectCode}/{name}" : null;

    public async Task<IReadOnlyList<ConfigItem>> ExportAsync(CancellationToken cancellationToken)
    {
        // 系统模板由模块预置，随租户开通写入，不进配置包
        var templates = await db.ExecuteInTransactionAsync(token => db.Templates.AsNoTracking().Where(template => !template.IsSystem).ToListAsync(token), cancellationToken).ConfigureAwait(false);
        return [.. templates.OrderBy(template => template.ObjectCode, StringComparer.Ordinal).ThenBy(template => template.Name, StringComparer.Ordinal).Select(template => new ConfigItem(
            $"{template.ObjectCode}/{template.Name}",
            template.Name,
            new JsonObject
            {
                ["objectCode"] = template.ObjectCode,
                ["name"] = template.Name,
                ["isDefault"] = template.IsDefault,
                ["layout"] = PrintLayoutDocument.ToNode(template.LayoutJson),
            }))];
    }

    public async Task<Result<ConfigApplyOutcome>> ApplyAsync(IReadOnlyList<ConfigItem> items, ConfigApplyContext context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(items);
        ArgumentNullException.ThrowIfNull(context);

        var warnings = new List<ConfigApplyWarning>();
        var prepared = new List<(string ObjectCode, string Name, bool IsDefault, string LayoutJson)>();
        foreach (var item in items)
        {
            var objectCode = item.Content["objectCode"]?.GetValue<string>() ?? string.Empty;
            if (catalog.Find(objectCode) is not { } printObject)
            {
                warnings.Add(new ConfigApplyWarning(item.Key, "ui.ops.config_package.warning.object_unknown"));
                continue;
            }

            // 包里可能是 v2，也可能是旧环境导出的 v1：v1 能升级就升级后存 v2，升级不了的按原样保存
            var stored = PrintLayoutDocument.Read(item.Content["layout"]);
            if (stored.V2 is null && stored.Legacy is null)
            {
                return AppError.Validation(FieldError.Validation($"{item.Key}.layout", "validation.option_invalid"));
            }

            var request = new SavePrintTemplateRequest
            {
                Name = item.Content["name"]?.GetValue<string>(),
                IsDefault = item.Content["isDefault"]?.GetValue<bool>() ?? false,
                Layout = stored.V2,
            };
            var problem = stored.V2 is not null ? PrintTemplateService.Check(request, printObject) : PrintTemplateService.CheckLegacy(request, stored.Legacy!, printObject);
            if (problem is { } invalid)
            {
                return invalid;
            }

            prepared.Add((objectCode, request.Name!.Trim(), request.IsDefault == true, stored.V2 is { } v2 ? PrintLayoutDocument.Serialize(v2) : PrintLayoutDocument.Serialize(stored.Legacy!)));
        }

        return await db.ExecuteInTransactionAsync(
            async token =>
            {
                int created = 0, updated = 0;
                foreach (var (objectCode, name, isDefault, layoutJson) in prepared)
                {
                    var siblings = await db.Templates.Where(template => template.ObjectCode == objectCode).ToListAsync(token).ConfigureAwait(false);
                    var current = siblings.Find(template => template.Name == name);
                    if (isDefault)
                    {
                        // 先把原默认模板降级并落库，再设本套：否则同一次保存里会撞唯一索引（一个对象至多一套默认）
                        var demoted = siblings.Where(template => template != current && template.IsDefault).ToList();
                        foreach (var other in demoted)
                        {
                            other.ClearDefault(context.Now, context.ActorId);
                        }

                        if (demoted.Count > 0)
                        {
                            await db.SaveChangesAsync(token).ConfigureAwait(false);
                        }
                    }

                    if (current is null)
                    {
                        db.Templates.Add(PrintTemplate.Create(objectCode, name, isDefault, layoutJson, isSystem: false, context.Now, context.ActorId));
                        created++;
                    }
                    else if (current.IsSystem)
                    {
                        continue;
                    }
                    else
                    {
                        current.Update(name, isDefault, layoutJson, context.Now, context.ActorId);
                        updated++;
                    }

                    await db.SaveChangesAsync(token).ConfigureAwait(false);
                }

                return Result.Ok(new ConfigApplyOutcome(created, updated, warnings));
            },
            cancellationToken).ConfigureAwait(false);
    }
}
