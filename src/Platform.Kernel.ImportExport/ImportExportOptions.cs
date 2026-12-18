namespace Platform.Kernel.ImportExport;

/// <summary>导入导出配置（配置节 <see cref="SectionName"/>）。</summary>
public sealed class ImportExportOptions
{
    public const string SectionName = "ImportExport";

    /// <summary>
    /// 日期时间按此时区写入文件、生成文件名时间戳（契约 §3.1「展示按租户时区」）。
    /// 租户时区尚未建模，暂用平台统一时区（ADR 0016 #7）。
    /// </summary>
    public string TimeZone { get; set; } = "Asia/Shanghai";

    /// <summary>导入文件的大小上限（字节），默认 10 MB。</summary>
    public long ImportMaxFileBytes { get; set; } = 10 * 1024 * 1024;

    /// <summary>一次导入的主表数据行上限，默认 20000（PRD NF-03 的 1 万行留有余量）。</summary>
    public int ImportMaxRows { get; set; } = 20000;
}
