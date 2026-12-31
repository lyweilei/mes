using Platform.Kernel.Schemas;

namespace Platform.Kernel.Printing;

/// <summary>
/// 打印的系统变量（ADR 0098）：由内核在渲染时注入，业务模块不提供。键用在 <c>{{键}}</c> 占位符里；
/// 名称资源键 <c>ui.kernel.print.sys.*</c>。
/// </summary>
public static class PrintSystemVariables
{
    public const string Date = "sys.date";
    public const string User = "sys.user";
    public const string FactoryName = "sys.factory.name";
    public const string FactoryLogo = "sys.factory.logo";
    public const string FactoryContact = "sys.factory.contact";
    public const string FactoryPhone = "sys.factory.phone";
    public const string FactoryAddress = "sys.factory.address";

    /// <summary>当前页码，仅页眉 / 页脚与正文里的文本可用。</summary>
    public const string Page = "sys.page";

    /// <summary>总页数；多图模式按展开后的页数计。</summary>
    public const string Pages = "sys.pages";

    /// <summary>设计器可选的系统变量，按展示顺序。</summary>
    public static IReadOnlyList<PrintFieldDto> All { get; } =
    [
        Of(Date, FieldType.Date, "date"),
        Of(User, FieldType.Text, "user"),
        Of(FactoryName, FieldType.Text, "factory_name"),
        Of(FactoryLogo, FieldType.Image, "factory_logo"),
        Of(FactoryContact, FieldType.Text, "factory_contact"),
        Of(FactoryPhone, FieldType.Text, "factory_phone"),
        Of(FactoryAddress, FieldType.Text, "factory_address"),
        Of(Page, FieldType.Integer, "page"),
        Of(Pages, FieldType.Integer, "pages"),
    ];

    /// <summary>是否系统变量键。</summary>
    public static bool IsSystemKey(string key) => All.Any(item => item.Key == key);

    private static PrintFieldDto Of(string key, FieldType type, string name) =>
        new() { Key = key, Type = type, LabelKey = $"ui.kernel.print.sys.{name}" };
}
