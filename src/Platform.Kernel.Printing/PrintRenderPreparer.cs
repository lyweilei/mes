using System.Globalization;
using Microsoft.Extensions.Options;
using Platform.Kernel.Attachments;
using Platform.Kernel.MultiTenancy;

namespace Platform.Kernel.Printing;

/// <summary>系统变量里需要查询租户与登录用户才能得到的部分；由宿主侧实现（租户管理 / 身份），打印内核只依赖这个接口。Scoped。</summary>
public interface IPrintSystemInfoProvider
{
    Task<PrintSystemInfo> GetAsync(CancellationToken cancellationToken);
}

/// <summary>工厂与登录用户信息；没有的项为空，印出来就是空。</summary>
/// <param name="UserName">登录用户名称。</param>
/// <param name="FactoryName">工厂名称。</param>
/// <param name="FactoryContact">工厂联系人。</param>
/// <param name="FactoryPhone">工厂联系电话。</param>
/// <param name="FactoryAddress">工厂联系地址。</param>
/// <param name="FactoryLogo">工厂 Logo 文件（图片附件内容）。</param>
public sealed record PrintSystemInfo(string? UserName, string? FactoryName, string? FactoryContact, string? FactoryPhone, string? FactoryAddress, byte[]? FactoryLogo)
{
    public static PrintSystemInfo Empty { get; } = new(null, null, null, null, null, null);
}

/// <summary>
/// 系统变量的来源：登录用户姓名取自用户查询（<see cref="IUserNameLookup"/>，由基础资料实现），工厂名称 / 联系人 / 电话取自租户记录（<see cref="ITenantAccessPolicy"/>）。
/// 租户记录里没有联系地址与 Logo，这两项暂为空；没有对应实现或没有记录时各项为空。
/// </summary>
internal sealed class PrintSystemInfoProvider(ITenantContext tenantContext, ITenantAccessPolicy tenants, IEnumerable<IUserNameLookup> users) : IPrintSystemInfoProvider
{
    public async Task<PrintSystemInfo> GetAsync(CancellationToken cancellationToken)
    {
        string? userName = null;
        if (tenantContext.UserId is { } userId && users.FirstOrDefault() is { } lookup)
        {
            userName = await lookup.FindNameAsync(userId, cancellationToken).ConfigureAwait(false);
        }

        TenantFactoryProfile? profile = null;
        if (tenantContext.TenantId is { } tenantId)
        {
            profile = await tenants.FindFactoryProfileAsync(tenantId, cancellationToken).ConfigureAwait(false);
        }

        return new PrintSystemInfo(userName, profile?.FactoryName, profile?.ContactName, profile?.ContactPhone, null, null);
    }
}

/// <summary>
/// 渲染前的准备（BE-324）：系统变量取值，图片组件 / 图片列需要的文件（上传的附件、字段里的附件、地址拉取）一次取齐，
/// 渲染器本身不碰数据库与网络。取不到的图按「没有这张图」处理。Scoped。
/// </summary>
internal sealed class PrintRenderPreparer(
    IAttachmentContentReader attachments,
    IPrintSystemInfoProvider systemInfo,
    PrintImageFetcher fetcher,
    IOptions<PrintOptions> options,
    TimeProvider timeProvider)
{
    public async Task<PrintRenderContext> PrepareAsync(PrintLayoutV2 layout, IReadOnlyList<PrintRecord> records, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(layout);
        ArgumentNullException.ThrowIfNull(records);

        var info = await systemInfo.GetAsync(cancellationToken).ConfigureAwait(false);
        var images = new Dictionary<string, byte[]>(StringComparer.Ordinal);

        // 先收集要读的附件 ID，一次读完，再按键分发
        var requests = new List<ImageRequest>();
        foreach (var element in layout.Elements)
        {
            switch (element.Type)
            {
                case PrintElementTypesV2.Image:
                    await CollectImageAsync(layout, element, records, info, requests, images, cancellationToken).ConfigureAwait(false);
                    break;
                case PrintElementTypesV2.DynamicTable:
                    CollectColumnImages(element, records, requests);
                    break;
            }
        }

        // 单据数据里的附件 ID 已经过单据查看权限；模板里用户直接提交的上传图只认模板图片对象，防止拿别的单据附件 ID 越权读图
        foreach (var upload in new[] { false, true })
        {
            var group = requests.Where(item => item.Upload == upload).ToList();
            if (group.Count == 0)
            {
                continue;
            }

            var files = await attachments.ReadImagesAsync([.. group.Select(item => item.Attachment).Distinct()], upload ? PrintImageAttachment.ObjectCode : null, PrintImageFetcher.MaxBytes, cancellationToken).ConfigureAwait(false);
            foreach (var (key, id, _) in group)
            {
                if (files.TryGetValue(id, out var bytes))
                {
                    images[key] = bytes;
                }
            }
        }

        return new PrintRenderContext { SystemValues = SystemValues(info), Images = images };
    }

    private async Task CollectImageAsync(
        PrintLayoutV2 layout,
        PrintElementV2 element,
        IReadOnlyList<PrintRecord> records,
        PrintSystemInfo info,
        List<ImageRequest> requests,
        Dictionary<string, byte[]> images,
        CancellationToken cancellationToken)
    {
        switch (element.Source)
        {
            case PrintImageSources.Upload when element.AttachmentId is { } id:
                for (var record = 0; record < records.Count; record++)
                {
                    requests.Add(new(PrintRenderContext.ImageKey(record, element.Id), id, Upload: true));
                }

                break;
            case PrintImageSources.Url when element.Url is { } url:
                if (await fetcher.FetchAsync(url, cancellationToken).ConfigureAwait(false) is { } fetched)
                {
                    for (var record = 0; record < records.Count; record++)
                    {
                        images[PrintRenderContext.ImageKey(record, element.Id)] = fetched;
                    }
                }

                break;
            case PrintImageSources.Field when element.Field == PrintSystemVariables.FactoryLogo:
                if (info.FactoryLogo is { } logo)
                {
                    for (var record = 0; record < records.Count; record++)
                    {
                        images[PrintRenderContext.ImageKey(record, element.Id)] = logo;
                    }
                }

                break;
            case PrintImageSources.Field when element.Field is { } field:
                for (var record = 0; record < records.Count; record++)
                {
                    if (!records[record].Attachments.TryGetValue(field, out var ids))
                    {
                        continue;
                    }

                    // 多图模式取全部，默认模式只取元素指定的那一张
                    var wanted = layout.Mode == PrintModes.MultiImage ? Enumerable.Range(1, ids.Count) : [Math.Max(element.Index ?? 1, 1)];
                    foreach (var index in wanted.Where(index => index <= ids.Count))
                    {
                        requests.Add(new(PrintRenderContext.ImageKey(record, element.Id, index), ids[index - 1], Upload: false));
                    }
                }

                break;
        }
    }

    /// <summary>动态列表里格式为「图片」的列：内容是单个明细列键，取该行该列的第一个附件；数据源为主表时只有一行，附件取主记录的。</summary>
    private static void CollectColumnImages(PrintElementV2 element, IReadOnlyList<PrintRecord> records, List<ImageRequest> requests)
    {
        var columns = element.Columns ?? [];
        if (element.DataSource is not { } source)
        {
            return;
        }

        for (var record = 0; record < records.Count; record++)
        {
            IReadOnlyList<IReadOnlyDictionary<string, IReadOnlyList<Guid>>> rows;
            if (source == PrintDataSources.Main)
            {
                rows = [records[record].Attachments];
            }
            else if (records[record].DetailAttachments.TryGetValue(source, out var detailRows))
            {
                rows = detailRows;
            }
            else
            {
                continue;
            }

            for (var row = 0; row < rows.Count; row++)
            {
                for (var column = 0; column < columns.Count; column++)
                {
                    if (columns[column].Format == PrintFormats.Image
                        && PrintText.Parse(columns[column].Content ?? string.Empty) is [{ IsKey: true } part]
                        && rows[row].TryGetValue(part.Text, out var ids) && ids.Count > 0)
                    {
                        requests.Add(new(PrintRenderContext.CellImageKey(record, element.Id, row, column), ids[0], Upload: false));
                    }
                }
            }
        }
    }

    private Dictionary<string, string?> SystemValues(PrintSystemInfo info)
    {
        var zone = ResolveZone();
        var today = TimeZoneInfo.ConvertTime(timeProvider.GetUtcNow(), zone).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        return new Dictionary<string, string?>(StringComparer.Ordinal)
        {
            [PrintSystemVariables.Date] = today,
            [PrintSystemVariables.User] = info.UserName,
            [PrintSystemVariables.FactoryName] = info.FactoryName,
            [PrintSystemVariables.FactoryContact] = info.FactoryContact,
            [PrintSystemVariables.FactoryPhone] = info.FactoryPhone,
            [PrintSystemVariables.FactoryAddress] = info.FactoryAddress,
        };
    }

    private TimeZoneInfo ResolveZone()
    {
        try
        {
            return TimeZoneInfo.FindSystemTimeZoneById(options.Value.TimeZone);
        }
        catch (TimeZoneNotFoundException)
        {
            return TimeZoneInfo.Utc;
        }
        catch (InvalidTimeZoneException)
        {
            return TimeZoneInfo.Utc;
        }
    }

    private readonly record struct ImageRequest(string Key, Guid Attachment, bool Upload);
}
