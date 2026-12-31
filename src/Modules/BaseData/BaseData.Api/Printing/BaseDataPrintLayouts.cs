using BaseData.Contracts.Materials;
using BaseData.Contracts.Routings;
using BaseData.Domain.Materials;
using BaseData.Domain.Routings;
using Platform.Kernel.Printing;

namespace BaseData.Api.Printing;

/// <summary>
/// 基础资料预置的打印模板（FE-306，F-K08）：物料二维码标签、工艺路线卡。随租户开通写入，租户可在「系统设置 → 打印模板」里改。
/// 字段键同对象的表单字段键；纸面文字是印出的内容，不是界面文案，故不走资源键（同 <c>PrintElement.Label</c>）。
/// </summary>
public static class BaseDataPrintLayouts
{
    public const string MaterialLabelName = "物料二维码标签";

    public const string RoutingCardName = "工艺路线卡";

    /// <summary>物料标签纸宽（毫米）。</summary>
    public const double LabelWidth = 60;

    /// <summary>物料标签纸高（毫米）。</summary>
    public const double LabelHeight = 40;

    public static IReadOnlyList<PrintPresetTemplate> Presets =>
    [
        new(MaterialObject.Code, MaterialLabelName, true, MaterialLabelV2()),
        new(RoutingObject.Code, RoutingCardName, true, RoutingCardV2()),
    ];

    /// <summary>
    /// 版面 v2 的预置（ADR 0098）：与 <see cref="MaterialLabel"/> 同版式。v2 坐标相对纸张左上角（含页边距）。
    /// 预置只写 v2（BE-325）；下面的 v1 版面仅用于升级器与旧版渲染的兼容测试。
    /// </summary>
    public static PrintLayoutV2 MaterialLabelV2() => new()
    {
        Paper = new PrintPaperV2
        {
            Size = PrintPaperPresets.Label60x40,
            WidthMm = LabelWidth,
            HeightMm = LabelHeight,
            Orientation = PrintOrientations.Portrait,
            Margin = new PrintMargin(2, 2, 2, 2),
        },
        Elements =
        [
            new PrintElementV2 { Id = "qr", Type = PrintElementTypesV2.QrCode, X = 2, Y = 6, Width = 26, Height = 26, Z = 0, Content = "{{" + MaterialFields.Code + "}}" },
            new PrintElementV2 { Id = "code", Type = PrintElementTypesV2.Text, X = 30, Y = 2, Width = 28, Height = 5, Z = 1, Content = "{{" + MaterialFields.Code + "}}", FontSize = 9, Bold = true },
            new PrintElementV2 { Id = "name", Type = PrintElementTypesV2.Text, X = 30, Y = 9, Width = 28, Height = 9, Z = 2, Content = "{{" + MaterialFields.Name + "}}", FontSize = 9 },
            new PrintElementV2 { Id = "spec", Type = PrintElementTypesV2.Text, X = 30, Y = 20, Width = 28, Height = 9, Z = 3, Content = "{{" + MaterialFields.Spec + "}}", FontSize = 8 },
            new PrintElementV2 { Id = "uom", Type = PrintElementTypesV2.Text, X = 30, Y = 31, Width = 28, Height = 5, Z = 4, Content = "单位：{{" + MaterialFields.UomId + "}}", FontSize = 8 },
            new PrintElementV2 { Id = "caption", Type = PrintElementTypesV2.Text, X = 2, Y = 33, Width = 26, Height = 4, Z = 5, Content = "{{" + MaterialFields.Code + "}}", FontSize = 6, Align = PrintAligns.Center },
        ],
    };

    /// <summary>版面 v2 的工艺路线卡：A4 横向，页眉印标题，正文是表头信息 + 工序动态列表，页脚印页码。</summary>
    public static PrintLayoutV2 RoutingCardV2() => new()
    {
        Paper = new PrintPaperV2
        {
            Size = PrintPaperPresets.A4,
            WidthMm = 297,
            HeightMm = 210,
            Orientation = PrintOrientations.Landscape,
            Margin = new PrintMargin(10, 10, 10, 10),
        },
        Header = new PrintHeaderFooter { HeightMm = 24, Center = "工艺路线卡", FontSize = 16, Bold = true, BorderWidth = 0.5 },
        Footer = new PrintHeaderFooter { HeightMm = 8, Center = "第 {{sys.page}} / {{sys.pages}} 页", FontSize = 9, BorderWidth = 0.5 },
        Elements =
        [
            new PrintElementV2 { Id = "code", Type = PrintElementTypesV2.Text, X = 10, Y = 36, Width = 70, Height = 6, Z = 0, Content = "路线编码：{{" + RoutingFields.Code + "}}", FontSize = 10 },
            new PrintElementV2 { Id = "name", Type = PrintElementTypesV2.Text, X = 82, Y = 36, Width = 80, Height = 6, Z = 1, Content = "路线名称：{{" + RoutingFields.Name + "}}", FontSize = 10 },
            new PrintElementV2 { Id = "version", Type = PrintElementTypesV2.Text, X = 164, Y = 36, Width = 40, Height = 6, Z = 2, Content = "版本：{{" + RoutingFields.VersionNo + "}}", FontSize = 10 },
            new PrintElementV2 { Id = "materials", Type = PrintElementTypesV2.Text, X = 10, Y = 44, Width = 250, Height = 6, Z = 3, Content = "适用物料：{{materials}}", FontSize = 10 },
            new PrintElementV2 { Id = "qr", Type = PrintElementTypesV2.QrCode, X = 266, Y = 36, Width = 21, Height = 21, Z = 4, Content = "{{" + RoutingFields.Code + "}}" },
            new PrintElementV2
            {
                Id = "steps", Type = PrintElementTypesV2.DynamicTable, X = 10, Y = 60, Width = 277, Height = 20, Z = 5,
                DataSource = RoutingFields.Steps, RowHeight = 8, ShowHeader = true,
                Columns =
                [
                    Column("序号", RoutingStepFields.SeqNo, 14, PrintAligns.Center),
                    Column("工序", RoutingStepFields.ProcessId, null, null),
                    Column("加工类型", RoutingStepFields.ProcessingType, 24, null),
                    Column("准备工时(h)", RoutingStepFields.SetupHours, 28, PrintAligns.Right),
                    Column("单件工时(h)", RoutingStepFields.UnitHours, 28, PrintAligns.Right),
                    Column("标准批量", RoutingStepFields.StandardBatch, 24, PrintAligns.Right),
                    Column("标准工时(h)", RoutingStepFields.StandardHours, 28, PrintAligns.Right),
                    Column("备注", RoutingStepFields.Remark, 50, null),
                ],
            },
        ],
    };

    private static PrintColumn Column(string title, string key, double? width, string? align) => new()
    {
        Title = title,
        Content = "{{" + key + "}}",
        Width = width,
        HeaderStyle = new PrintTextStyle { FontSize = 10, Bold = true, Align = align },
        RowStyle = new PrintTextStyle { FontSize = 10, Align = align },
    };

    /// <summary>（旧版 v1，仅兼容测试用）60 × 40 毫米标签：左侧二维码（内容为物料编码），右侧编码、名称、规格、单位。</summary>
    public static PrintLayout MaterialLabel() => new()
    {
        Paper = new PrintPaper { Size = PrintPaperSizes.Custom, WidthMm = LabelWidth, HeightMm = LabelHeight, Orientation = PrintOrientations.Portrait, MarginMm = 2 },
        Elements =
        [
            new PrintElement
            {
                Id = "qr", Type = PrintElementTypes.Barcode, Band = PrintBands.Body, X = 0, Y = 4, Width = 26, Height = 26,
                Text = "{{" + MaterialFields.Code + "}}", BarcodeFormat = PrintBarcodeFormats.QrCode,
            },
            new PrintElement
            {
                Id = "code", Type = PrintElementTypes.Field, Band = PrintBands.Body, X = 28, Y = 0, Width = 28, Height = 5,
                FieldKey = MaterialFields.Code, FontSize = 9, Bold = true,
            },
            new PrintElement
            {
                Id = "name", Type = PrintElementTypes.Field, Band = PrintBands.Body, X = 28, Y = 7, Width = 28, Height = 9,
                FieldKey = MaterialFields.Name, FontSize = 9,
            },
            new PrintElement
            {
                Id = "spec", Type = PrintElementTypes.Field, Band = PrintBands.Body, X = 28, Y = 18, Width = 28, Height = 9,
                FieldKey = MaterialFields.Spec, FontSize = 8,
            },
            new PrintElement
            {
                Id = "uom", Type = PrintElementTypes.Field, Band = PrintBands.Body, X = 28, Y = 29, Width = 28, Height = 5,
                FieldKey = MaterialFields.UomId, Label = "单位：", FontSize = 8,
            },
            new PrintElement
            {
                Id = "caption", Type = PrintElementTypes.Text, Band = PrintBands.Body, X = 0, Y = 31, Width = 26, Height = 4,
                Text = "{{" + MaterialFields.Code + "}}", FontSize = 6, Align = PrintAligns.Center,
            },
        ],
    };

    /// <summary>A4 横向工艺路线卡：表头（编码、名称、版本、状态、适用物料）+ 工序明细表，页脚印页码。</summary>
    public static PrintLayout RoutingCard() => new()
    {
        Paper = new PrintPaper { Size = PrintPaperSizes.A4, Orientation = PrintOrientations.Landscape, MarginMm = 10, HeaderHeightMm = 22, FooterHeightMm = 8 },
        Elements =
        [
            new PrintElement
            {
                Id = "title", Type = PrintElementTypes.Text, Band = PrintBands.Header, X = 0, Y = 0, Width = 200, Height = 9,
                Text = "工艺路线卡", FontSize = 16, Bold = true, Align = PrintAligns.Center,
            },
            new PrintElement
            {
                Id = "code", Type = PrintElementTypes.Field, Band = PrintBands.Header, X = 0, Y = 11, Width = 70, Height = 5,
                FieldKey = RoutingFields.Code, Label = "路线编码：", FontSize = 10,
            },
            new PrintElement
            {
                Id = "name", Type = PrintElementTypes.Field, Band = PrintBands.Header, X = 72, Y = 11, Width = 80, Height = 5,
                FieldKey = RoutingFields.Name, Label = "路线名称：", FontSize = 10,
            },
            new PrintElement
            {
                Id = "version", Type = PrintElementTypes.Field, Band = PrintBands.Header, X = 154, Y = 11, Width = 40, Height = 5,
                FieldKey = RoutingFields.VersionNo, Label = "版本：", FontSize = 10,
            },
            new PrintElement
            {
                Id = "materials", Type = PrintElementTypes.Text, Band = PrintBands.Header, X = 0, Y = 17, Width = 194, Height = 5,
                Text = "适用物料：{{materials}}", FontSize = 10,
            },
            new PrintElement
            {
                Id = "qr", Type = PrintElementTypes.Barcode, Band = PrintBands.Header, X = 196, Y = 0, Width = 21, Height = 21,
                Text = "{{" + RoutingFields.Code + "}}", BarcodeFormat = PrintBarcodeFormats.QrCode,
            },
            new PrintElement
            {
                Id = "steps", Type = PrintElementTypes.Table, Band = PrintBands.Body, X = 0, Y = 2, Width = 277, Height = 20,
                DetailKey = RoutingFields.Steps, RowHeight = 8, FontSize = 10,
                Columns =
                [
                    new PrintTableColumn { Title = "序号", FieldKey = RoutingStepFields.SeqNo, Width = 14, Align = PrintAligns.Center },
                    new PrintTableColumn { Title = "工序", FieldKey = RoutingStepFields.ProcessId },
                    new PrintTableColumn { Title = "加工类型", FieldKey = RoutingStepFields.ProcessingType, Width = 24 },
                    new PrintTableColumn { Title = "准备工时(h)", FieldKey = RoutingStepFields.SetupHours, Width = 28, Align = PrintAligns.Right },
                    new PrintTableColumn { Title = "单件工时(h)", FieldKey = RoutingStepFields.UnitHours, Width = 28, Align = PrintAligns.Right },
                    new PrintTableColumn { Title = "标准批量", FieldKey = RoutingStepFields.StandardBatch, Width = 24, Align = PrintAligns.Right },
                    new PrintTableColumn { Title = "标准工时(h)", FieldKey = RoutingStepFields.StandardHours, Width = 28, Align = PrintAligns.Right },
                    new PrintTableColumn { Title = "备注", FieldKey = RoutingStepFields.Remark, Width = 50 },
                ],
            },
            new PrintElement
            {
                Id = "page", Type = PrintElementTypes.Text, Band = PrintBands.Footer, X = 0, Y = 1, Width = 277, Height = 5,
                Text = "第 {{page}} / {{pages}} 页", FontSize = 9, Align = PrintAligns.Center,
            },
        ],
    };
}
