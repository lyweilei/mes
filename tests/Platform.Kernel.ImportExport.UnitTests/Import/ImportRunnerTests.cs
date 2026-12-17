using System.Text.Json;
using Platform.Kernel.ImportExport.Import;
using Platform.Kernel.Importing;
using Platform.Kernel.Jobs;

namespace Platform.Kernel.ImportExport.UnitTests.Import;

public sealed class ImportRunnerTests
{
    private const string Object = "basedata.material";

    private static readonly JsonSerializerOptions _web = new(JsonSerializerDefaults.Web);

    private static (string, string?)[] Material(string name, params (string, string?)[] extra) =>
        [("name", name), ("categoryId", "紧固件"), ("materialType", "外购件"), ("uomId", "个"), .. extra];

    private static async Task<byte[]> MaterialFileAsync(ImportPlan plan, params (string, string?)[][] rows) =>
        await ImportTestKit.FileAsync(ImportTestKit.Sheet(plan.Main, rows));

    private static Task<ImportOutcome> RunAsync(ImportRunner runner, ImportPlan plan, byte[] file, string mode = ImportModes.Partial, bool dryRun = false, int maxRows = 1000, FakeJobContext? job = null) =>
        runner.RunAsync(plan, file, mode, dryRun, maxRows, job ?? new FakeJobContext(), CancellationToken.None);

    private static List<string?[]> Receipt(ImportOutcome outcome, string sheet) =>
        [.. ImportWorkbook.ReadSheet(outcome.Receipt!, sheet).Select(row => row.Cells.Select(ImportCellParser.CellText).ToArray())];

    [Fact]
    public async Task Partial_SavesValidRowsAndReportsEachFailureInReceipt()
    {
        var plan = ImportTestKit.MaterialPlan();
        var handler = new FakeImportHandler(Object);
        var file = await MaterialFileAsync(
            plan,
            Material("好料一"),
            Material("rejected-料"),
            Material("好料二", ("ext.shelf_life_days", "abc")),
            Material("好料三"),
            [("name", "缺必填")]);

        var outcome = await RunAsync(ImportTestKit.Runner(handler), plan, file);

        outcome.Total.ShouldBe(5);
        outcome.Succeeded.ShouldBe(2);
        outcome.Failed.ShouldBe(3);
        outcome.Committed.ShouldBeTrue();
        handler.Saved.Select(record => record.Values["name"].GetString()).ShouldBe(["好料一", "好料三"]);
        handler.Saved.Select(record => record.RowNumber).ShouldBe([2, 5]);
        // 内核校验失败的行不会走到处理器
        handler.Validated.Select(record => record.Values["name"].GetString()).ShouldBe(["好料一", "rejected-料", "好料三"]);

        var rows = Receipt(outcome, plan.Main.Name);
        rows.Count.ShouldBe(1 + 3);
        var header = rows[0];
        header[^3].ShouldBe("行号");
        header[^1].ShouldBe("错误原因");
        rows.Skip(1).Select(row => row[^3]).ShouldBe(["3", "4", "6"]);
        rows.Skip(1).Select(row => row[^2]).ShouldAllBe(status => status == "失败");
        rows[1][^1].ShouldBe("error.kernel.import.rejected_for_test");
        rows[2][^1]!.ShouldContain(ImportTestKit.Header(plan.Main, "ext.shelf_life_days") + "：请输入整数");
        rows[3][^1]!.ShouldContain(ImportTestKit.Header(plan.Main, "categoryId") + "：必填");
        // 原数据逐列保留，修正后可直接重新上传
        rows[1][Array.IndexOf(header, ImportPlanner.DisplayHeader(plan.Main.Columns.First(column => column.Field.Key == "name")))].ShouldBe("rejected-料");
    }

    [Fact]
    public async Task Partial_UnexpectedHandlerException_FailsOnlyThatRow()
    {
        var plan = ImportTestKit.MaterialPlan();
        var handler = new FakeImportHandler(Object) { ThrowOnSaveRow = 3 };
        var file = await MaterialFileAsync(plan, Material("甲"), Material("乙"), Material("丙"));

        var outcome = await RunAsync(ImportTestKit.Runner(handler), plan, file);

        outcome.Succeeded.ShouldBe(2);
        outcome.Failed.ShouldBe(1);
        handler.Saved.Count.ShouldBe(2);
        Receipt(outcome, plan.Main.Name)[1][^1].ShouldBe(TestData.Texts.Text("ui.kernel.import.row.unexpected"));
    }

    [Fact]
    public async Task AllOrNothing_WithAnyFailure_SavesNothingAndReceiptListsEveryRow()
    {
        var plan = ImportTestKit.MaterialPlan();
        var handler = new FakeImportHandler(Object);
        var file = await MaterialFileAsync(plan, Material("好料一"), Material("rejected-料"), Material("好料三"));

        var outcome = await RunAsync(ImportTestKit.Runner(handler), plan, file, ImportModes.AllOrNothing);

        outcome.Committed.ShouldBeFalse();
        outcome.Succeeded.ShouldBe(2);
        outcome.Failed.ShouldBe(1);
        handler.Saved.ShouldBeEmpty();
        handler.SaveAllCalls.ShouldBe(0);

        var rows = Receipt(outcome, plan.Main.Name);
        rows.Skip(1).Select(row => row[^2]).ShouldBe(["未导入", "失败", "未导入"]);
        rows[1][^1].ShouldBeNullOrEmpty();
    }

    [Fact]
    public async Task AllOrNothing_WithoutFailure_SavesAllInOneCall()
    {
        var plan = ImportTestKit.MaterialPlan();
        var handler = new FakeImportHandler(Object);
        var file = await MaterialFileAsync(plan, Material("甲"), Material("乙"));

        var outcome = await RunAsync(ImportTestKit.Runner(handler), plan, file, ImportModes.AllOrNothing);

        outcome.Committed.ShouldBeTrue();
        outcome.Failed.ShouldBe(0);
        outcome.Receipt.ShouldBeNull();
        handler.SaveAllCalls.ShouldBe(1);
        handler.Saved.Count.ShouldBe(2);
    }

    [Fact]
    public async Task AllOrNothing_WhenBatchSaveFails_MarksEveryRow()
    {
        var plan = ImportTestKit.MaterialPlan();
        var handler = new FakeImportHandler(Object) { FailSaveAll = true };
        var file = await MaterialFileAsync(plan, Material("甲"), Material("乙"));

        var outcome = await RunAsync(ImportTestKit.Runner(handler), plan, file, ImportModes.AllOrNothing);

        outcome.Committed.ShouldBeFalse();
        outcome.Failed.ShouldBe(2);
        outcome.Succeeded.ShouldBe(0);
        Receipt(outcome, plan.Main.Name).Skip(1).Select(row => row[^1]!).ShouldAllBe(text => text.Contains("整批导入保存失败", StringComparison.Ordinal));
    }

    [Fact]
    public async Task DryRun_ValidatesButNeverSaves()
    {
        var plan = ImportTestKit.MaterialPlan();
        var handler = new FakeImportHandler(Object);
        var file = await MaterialFileAsync(plan, Material("甲"), Material("rejected-乙"));

        var outcome = await RunAsync(ImportTestKit.Runner(handler), plan, file, dryRun: true);

        outcome.Committed.ShouldBeFalse();
        outcome.Succeeded.ShouldBe(1);
        outcome.Failed.ShouldBe(1);
        handler.Saved.ShouldBeEmpty();
        handler.Validated.Count.ShouldBe(2);
    }

    [Fact]
    public async Task ReportsProgress_AndSkipsBlankRows()
    {
        var plan = ImportTestKit.MaterialPlan();
        var handler = new FakeImportHandler(Object);
        var job = new FakeJobContext();
        var file = await MaterialFileAsync(plan, Material("甲"), [], Material("乙"));

        var outcome = await RunAsync(ImportTestKit.Runner(handler), plan, file, job: job);

        outcome.Total.ShouldBe(2);
        handler.Saved.Select(record => record.RowNumber).ShouldBe([2, 4]); // 空行不计数，行号仍与 Excel 一致
        job.Progress.First().ShouldBe((0, 4));
        job.Progress.Last().ShouldBe((4, 4));
    }

    [Fact]
    public async Task HeaderMissingRequiredColumn_FailsWithTemplateMismatch()
    {
        var plan = ImportTestKit.MaterialPlan();
        var file = await ImportTestKit.FileAsync(new WorkbookSheet(plan.Main.Name, ["名称"], [["甲"]]));

        var exception = await Should.ThrowAsync<JobFailedException>(() => RunAsync(ImportTestKit.Runner(new FakeImportHandler(Object)), plan, file));

        exception.MessageKey.ShouldBe("error.kernel.import.template_mismatch");
        exception.Args["sheet"].ShouldBe(plan.Main.Name);
        exception.Args["columns"].ShouldContain(ImportTestKit.Header(plan.Main, "categoryId"));
    }

    [Fact]
    public async Task HeaderWithoutRequiredMark_IsAccepted_AndUnknownColumnsAreIgnored()
    {
        var plan = ImportTestKit.MaterialPlan();
        var headers = plan.Main.Columns.Select(column => column.Header).Append("备注列").ToList();
        var row = plan.Main.Columns.Select(column => column.Field.Key switch
        {
            "name" => "甲",
            "categoryId" => "紧固件",
            "materialType" => "外购件",
            "uomId" => "个",
            _ => null,
        }).Append("随便写点").ToList();
        var file = await ImportTestKit.FileAsync(new WorkbookSheet(plan.Main.Name, headers, [row]));
        var handler = new FakeImportHandler(Object);

        var outcome = await RunAsync(ImportTestKit.Runner(handler), plan, file);

        outcome.Succeeded.ShouldBe(1);
        handler.Saved.Count.ShouldBe(1);
    }

    [Fact]
    public async Task NoDataRows_Fails()
    {
        var plan = ImportTestKit.MaterialPlan();
        var file = await MaterialFileAsync(plan);

        var exception = await Should.ThrowAsync<JobFailedException>(() => RunAsync(ImportTestKit.Runner(new FakeImportHandler(Object)), plan, file));

        exception.MessageKey.ShouldBe("error.kernel.import.no_rows");
    }

    [Fact]
    public async Task TooManyRows_Fails()
    {
        var plan = ImportTestKit.MaterialPlan();
        var file = await MaterialFileAsync(plan, Material("甲"), Material("乙"), Material("丙"));

        var exception = await Should.ThrowAsync<JobFailedException>(() => RunAsync(ImportTestKit.Runner(new FakeImportHandler(Object)), plan, file, maxRows: 2));

        exception.MessageKey.ShouldBe("error.kernel.import.too_many_rows");
        exception.Args["max"].ShouldBe("2");
    }

    [Fact]
    public async Task NotAnXlsx_FailsWithFileInvalid()
    {
        var plan = ImportTestKit.MaterialPlan();

        var exception = await Should.ThrowAsync<JobFailedException>(() => RunAsync(ImportTestKit.Runner(new FakeImportHandler(Object)), plan, "这不是 xlsx"u8.ToArray()));

        exception.MessageKey.ShouldBe("error.kernel.import.file_invalid");
    }

    // ── 主从（BOM 表头 + 明细）──────────────────────────────────────────────

    private static (string, string?)[] Bom(string code, string version = "V1", params (string, string?)[] extra) =>
        [("code", code), ("parentMaterialId", "成品A"), ("versionNo", version), .. extra];

    private static (string, string?)[] Line(string code, string material = "螺丝", string qty = "2", params (string, string?)[] extra) =>
        [(ImportTestKit.LinkKey, code), ("childMaterialId", material), ("qty", qty), .. extra];

    [Fact]
    public async Task MasterDetail_GroupsDetailRowsUnderTheirHeader()
    {
        var plan = ImportTestKit.BomPlan();
        var handler = new FakeImportHandler("basedata.bom") { RejectKey = "versionNo" };
        var file = await ImportTestKit.FileAsync(
            ImportTestKit.Sheet(plan.Main, Bom("B1"), Bom("B2", "V2")),
            ImportTestKit.Sheet(plan.Details[0], Line("B1"), Line("B2", "垫片", "1.5"), Line("B1", "螺母", "4", ("ext.position_no", "P2"))));

        var outcome = await RunAsync(ImportTestKit.Runner(handler), plan, file);

        outcome.Failed.ShouldBe(0);
        handler.Saved.Count.ShouldBe(2);
        var first = handler.Saved.Single(record => record.Values["code"].GetString() == "B1");
        first.Details["lines"].Count.ShouldBe(2);
        first.Details["lines"][1].References["childMaterialId"].ShouldBe("螺母");
        first.Details["lines"][1].Values["qty"].GetString().ShouldBe("4");
        first.Details["lines"][1].Values["ext"].GetProperty("position_no").GetString().ShouldBe("P2");
        first.Details["lines"].Select(line => line.RowNumber).ShouldBe([2, 4]);
        handler.Saved.Single(record => record.Values["code"].GetString() == "B2").Details["lines"].Count.ShouldBe(1);
    }

    [Fact]
    public async Task MasterDetail_DetailRowError_FailsWholeRecordAndReceiptKeepsItsRows()
    {
        var plan = ImportTestKit.BomPlan();
        var handler = new FakeImportHandler("basedata.bom");
        var file = await ImportTestKit.FileAsync(
            ImportTestKit.Sheet(plan.Main, Bom("B1"), Bom("B2")),
            ImportTestKit.Sheet(plan.Details[0], Line("B1"), Line("B1", "螺母", "很多"), Line("B2")));

        var outcome = await RunAsync(ImportTestKit.Runner(handler), plan, file);

        outcome.Succeeded.ShouldBe(1);
        outcome.Failed.ShouldBe(1);
        handler.Saved.Select(record => record.Values["code"].GetString()).ShouldBe(["B2"]);

        var main = Receipt(outcome, plan.Main.Name);
        main.Count.ShouldBe(2);
        main[1][^1]!.ShouldContain(plan.Details[0].Name);
        main[1][^1]!.ShouldContain("3");

        // 明细回执：同一记录的全部明细行，出错的标「失败」，其余「未导入」
        var lines = Receipt(outcome, plan.Details[0].Name);
        lines.Skip(1).Select(row => row[^3]).ShouldBe(["2", "3"]);
        lines.Skip(1).Select(row => row[^2]).ShouldBe(["未导入", "失败"]);
        lines[2][^1]!.ShouldContain(ImportTestKit.Header(plan.Details[0], "qty"));
    }

    [Fact]
    public async Task MasterDetail_OrphanDetailRow_IsReported_AndDuplicateKeyRejected()
    {
        var plan = ImportTestKit.BomPlan();
        var handler = new FakeImportHandler("basedata.bom");
        var file = await ImportTestKit.FileAsync(
            ImportTestKit.Sheet(plan.Main, Bom("B1"), Bom("B1", "V2")),
            ImportTestKit.Sheet(plan.Details[0], Line("B1"), Line("NOPE")));

        var outcome = await RunAsync(ImportTestKit.Runner(handler), plan, file);

        outcome.Total.ShouldBe(3); // 两个主表行 + 一条找不到主表的明细行
        outcome.Failed.ShouldBe(2);
        handler.Saved.Select(record => record.RowNumber).ShouldBe([2]);

        Receipt(outcome, plan.Main.Name)[1][^1]!.ShouldContain("第 2 行重复");
        var lines = Receipt(outcome, plan.Details[0].Name);
        lines.Count.ShouldBe(2);
        lines[1][^1]!.ShouldContain("NOPE");
    }

    [Fact]
    public async Task MasterDetail_MissingKey_AndMinRows_AreReported()
    {
        var plan = ImportTestKit.BomPlan();
        var handler = new FakeImportHandler("basedata.bom");
        var file = await ImportTestKit.FileAsync(
            ImportTestKit.Sheet(plan.Main, [("parentMaterialId", "成品A"), ("versionNo", "V1")], Bom("B2")),
            ImportTestKit.Sheet(plan.Details[0]));

        var outcome = await RunAsync(ImportTestKit.Runner(handler), plan, file);

        outcome.Failed.ShouldBe(2);
        handler.Saved.ShouldBeEmpty();
        var rows = Receipt(outcome, plan.Main.Name);
        rows[1][^1]!.ShouldContain(ImportTestKit.Header(plan.Main, "code") + "：必填");
        rows[2][^1]!.ShouldContain("至少 1 行");
    }

    [Fact]
    public async Task MasterDetail_DetailSheetRenamed_IsFoundByPosition()
    {
        var plan = ImportTestKit.BomPlan();
        var handler = new FakeImportHandler("basedata.bom");
        var detail = ImportTestKit.Sheet(plan.Details[0], Line("B1"));
        var file = await ImportTestKit.FileAsync(ImportTestKit.Sheet(plan.Main, Bom("B1")), detail with { Name = "我改了名" });

        var outcome = await RunAsync(ImportTestKit.Runner(handler), plan, file);

        outcome.Failed.ShouldBe(0);
        handler.Saved.Single().Details["lines"].Count.ShouldBe(1);
    }

    [Fact]
    public void Result_SerializesAsCamelCase()
    {
        var json = JsonSerializer.Serialize(
            new ImportResultDto { ObjectCode = Object, Mode = ImportModes.Partial, DryRun = false, Total = 3, Succeeded = 2, Failed = 1, Committed = true },
            _web);

        json.ShouldBe("{\"objectCode\":\"basedata.material\",\"mode\":\"partial\",\"dryRun\":false,\"total\":3,\"succeeded\":2,\"failed\":1,\"committed\":true}");
    }
}
