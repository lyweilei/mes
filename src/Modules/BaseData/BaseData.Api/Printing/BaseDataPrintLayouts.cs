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
        new(MaterialObject.Code, MaterialLabelName, true, MaterialLabel()),
        new(RoutingObject.Code, RoutingCardName, true, RoutingCard()),
    ];

    /// <summary>60 × 40 毫米标签：左侧二维码（内容为物料编码），右侧编码、名称、规格、单位。</summary>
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
