namespace Platform.Kernel.Printing;

/// <summary>打印配置（配置节 <c>Printing</c>）。</summary>
public sealed class PrintOptions
{
    public const string SectionName = "Printing";

    /// <summary>
    /// 同步打印一次最多的记录数；超过时改走后台任务（任务中心，<see cref="AsyncMaxRecords"/> 为上限）。
    /// </summary>
    public int SyncMaxRecords { get; set; } = 100;

    /// <summary>多图模式下每条数据最多展开的张数，超出的忽略。平台级设置，租户不可改。</summary>
    public int MaxImagesPerRecord { get; set; } = 20;

    /// <summary>引用字段在字段清单里展开的最大层数。</summary>
    public int ReferenceExpandDepth { get; set; } = 2;

    /// <summary>后台打印一次最多的记录数。</summary>
    public int AsyncMaxRecords { get; set; } = 5000;

    /// <summary>
    /// 渲染用字体，按顺序回退。默认依次尝试常见的中文字体；部署时应在镜像里安装其一（如 Noto Sans CJK SC），
    /// 否则中文会显示为方块。QuestPDF 会从系统字体目录与 <see cref="FontDirectory"/> 查找。
    /// </summary>
    public string[] FontFamilies { get; set; } = ["Noto Sans CJK SC", "Source Han Sans SC", "Microsoft YaHei", "PingFang SC", "WenQuanYi Zen Hei", "Arial"];

    /// <summary>附加字体目录（<c>.ttf</c> / <c>.otf</c> 等），首次渲染时登记；为空则只用系统字体与应用目录里的字体。</summary>
    public string? FontDirectory { get; set; }

    /// <summary>下载文件名里时间戳使用的时区（IANA 名）；租户时区尚未建模，先用平台统一时区。</summary>
    public string TimeZone { get; set; } = "Asia/Shanghai";

    /// <summary>是否使用系统已安装的字体（默认是）。关闭后只用应用目录与 <see cref="FontDirectory"/> 里的字体，输出与运行环境无关。</summary>
    public bool UseSystemFonts { get; set; } = true;
}
