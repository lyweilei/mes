using Microsoft.EntityFrameworkCore;
using Platform.Kernel.Printing.Domain;
using Platform.Kernel.Printing.Persistence;

namespace Platform.Kernel.Printing;

/// <summary>开通租户时写入模块预置的打印模板（FE-306）。同一租户并发开通用租户级排他锁串行。Scoped。</summary>
internal sealed class PrintTemplateProvisioning(PrintDbContext db, PrintCatalog catalog, MultiTenancy.ITenantContext tenantContext, TimeProvider timeProvider) : IPrintTemplateProvisioning
{
    public async Task EnsureAsync(IReadOnlyList<PrintPresetTemplate> presets, Guid actorId, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(presets);
        if (tenantContext.TenantId is null)
        {
            throw new InvalidOperationException("写入预置打印模板需要租户上下文。");
        }

        foreach (var preset in presets)
        {
            if (catalog.Find(preset.ObjectCode) is not { } printObject)
            {
                throw new InvalidOperationException($"预置打印模板 '{preset.Name}' 的对象 '{preset.ObjectCode}' 不是可打印对象。");
            }

            var request = new SavePrintTemplateRequest { Name = preset.Name, IsDefault = preset.IsDefault, Layout = preset.Layout };
            if (PrintTemplateService.Check(request, printObject) is { } invalid)
            {
                throw new InvalidOperationException($"预置打印模板 '{preset.Name}' 的版面未通过校验：{invalid.Code.Code}。");
            }
        }

        var now = timeProvider.GetUtcNow();
        await db.ExecuteInTransactionAsync(
            async token =>
            {
                var key = $"kernel.print_presets:{tenantContext.TenantId}";
                await db.Database.ExecuteSqlAsync($"select pg_advisory_xact_lock(hashtextextended({key}, 0))", token).ConfigureAwait(false);

                foreach (var preset in presets)
                {
                    var siblings = await db.Templates.AsNoTracking().Where(template => template.ObjectCode == preset.ObjectCode).ToListAsync(token).ConfigureAwait(false);
                    if (siblings.Exists(template => template.Name == preset.Name))
                    {
                        continue;
                    }

                    var isDefault = preset.IsDefault && !siblings.Exists(template => template.IsDefault);
                    db.Templates.Add(PrintTemplate.Create(preset.ObjectCode, preset.Name, isDefault, preset.Layout, isSystem: true, now, actorId));
                    await db.SaveChangesAsync(token).ConfigureAwait(false);
                }
            },
            cancellationToken).ConfigureAwait(false);
    }
}
