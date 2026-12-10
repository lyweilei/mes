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
}
