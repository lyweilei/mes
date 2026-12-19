using System.Globalization;
using Platform.Kernel.ImportExport.Import;
using Platform.Kernel.Importing;
using Platform.Kernel.Jobs;

namespace Platform.Kernel.ImportExport.UnitTests.Import;

/// <summary>
/// 导入验收（QA-301）：1 万行含 50 行错误，回执逐行准确；整批模式有错即全部不落库；任务进度持续上报（页面靠它轮询，不会卡死）。
/// 错误行均匀散布并混用三类错误（必填缺失、格式错误、处理器业务规则拒绝），以便逐行核对回执。
/// </summary>
public sealed class ImportScaleTests
{
    private const string Object = "basedata.material";
    private const int Rows = 10_000;
    private const int BadRows = 50;

    private static readonly TimeSpan _budget = TimeSpan.FromMinutes(1);

    /// <summary>错误行的下标（0 起）：每 200 行一个，共 50 个。</summary>
    private static readonly int[] _badIndexes = [.. Enumerable.Range(0, BadRows).Select(index => (index * (Rows / BadRows)) + 7)];

    private static string FileRow(int index) => (index + 2).ToString(CultureInfo.InvariantCulture); // 表头为第 1 行

    /// <summary>错误类型按序号轮换：0 缺必填，1 整数格式错，2 处理器拒绝。</summary>
    private static int KindOf(int badOrdinal) => badOrdinal % 3;

    private static (string, string?)[] Good(int index) =>
        [("name", $"物料{index:D5}"), ("categoryId", "紧固件"), ("materialType", "外购件"), ("uomId", "个")];

    private static (string, string?)[] Row(int index)
    {
        var ordinal = Array.IndexOf(_badIndexes, index);
        var row = Good(index);
        return ordinal < 0
            ? row
            : KindOf(ordinal) switch
            {
                0 => [row[0], row[2], row[3]],
                1 => [.. row, ("ext.shelf_life_days", "abc")],
                _ => [("name", $"reject-{row[0].Item2}"), .. row.Skip(1)],
            };
    }

    private static async Task<(ImportPlan Plan, byte[] File)> BuildFileAsync(Func<int, (string, string?)[]> row)
    {
        var plan = ImportTestKit.MaterialPlan();
        var file = await ImportTestKit.FileAsync(ImportTestKit.Sheet(plan.Main, [.. Enumerable.Range(0, Rows).Select(row)]));
        return (plan, file);
    }

    private static Task<ImportOutcome> RunAsync(ImportRunner runner, ImportPlan plan, byte[] file, string mode, bool dryRun, FakeJobContext job, int maxRows = 20_000) =>
        runner.RunAsync(plan, file, mode, dryRun, maxRows, job, CancellationToken.None);

    private static List<string?[]> Receipt(ImportOutcome outcome, string sheet) =>
        [.. ImportWorkbook.ReadSheet(outcome.Receipt!, sheet).Select(row => row.Cells.Select(ImportCellParser.CellText).ToArray())];

    [Fact]
    public async Task Partial_TenThousandRowsWithFiftyErrors_ReceiptListsEveryBadRowExactly()
    {
        var (plan, file) = await BuildFileAsync(Row);
        var handler = new FakeImportHandler(Object);

        var started = TimeProvider.System.GetTimestamp();
        var outcome = await RunAsync(ImportTestKit.Runner(handler), plan, file, ImportModes.Partial, dryRun: false, new FakeJobContext());
        TimeProvider.System.GetElapsedTime(started).ShouldBeLessThan(_budget);

        outcome.Total.ShouldBe(Rows);
        outcome.Failed.ShouldBe(BadRows);
        outcome.Succeeded.ShouldBe(Rows - BadRows);
        outcome.Committed.ShouldBeTrue();
        handler.Saved.Count.ShouldBe(Rows - BadRows);
        handler.Saved.Select(record => record.RowNumber)
            .ShouldBe(Enumerable.Range(0, Rows).Where(index => !_badIndexes.Contains(index)).Select(index => index + 2));

        // 回执只含失败行，行号（文件中的行）与错误原因逐行对得上
        var rows = Receipt(outcome, plan.Main.Name);
        rows.Count.ShouldBe(1 + BadRows);
        rows.Skip(1).Select(row => row[^3]).ShouldBe(_badIndexes.Select(FileRow));
        rows.Skip(1).Select(row => row[^2]).ShouldAllBe(status => status == "失败");

        var nameColumn = Array.IndexOf(rows[0], ImportPlanner.DisplayHeader(plan.Main.Columns.First(column => column.Field.Key == "name")));
        for (var ordinal = 0; ordinal < BadRows; ordinal++)
        {
            var row = rows[ordinal + 1];
            row[nameColumn]!.ShouldEndWith($"物料{_badIndexes[ordinal]:D5}"); // 原数据逐列保留，修正后可直接重新上传
            switch (KindOf(ordinal))
            {
                case 0:
                    row[^1].ShouldBe(ImportTestKit.Header(plan.Main, "categoryId") + "：必填");
                    break;
                case 1:
                    row[^1]!.ShouldContain(ImportTestKit.Header(plan.Main, "ext.shelf_life_days") + "：请输入整数");
                    break;
                default:
                    row[^1].ShouldBe("error.kernel.import.rejected_for_test");
                    break;
            }
        }
    }

    [Fact]
    public async Task AllOrNothing_TenThousandRowsWithFiftyErrors_SavesNothingAndFlagsTheRest()
    {
        var (plan, file) = await BuildFileAsync(Row);
        var handler = new FakeImportHandler(Object);

        var outcome = await RunAsync(ImportTestKit.Runner(handler), plan, file, ImportModes.AllOrNothing, dryRun: false, new FakeJobContext());

        outcome.Committed.ShouldBeFalse();
        outcome.Total.ShouldBe(Rows);
        outcome.Failed.ShouldBe(BadRows);
        outcome.Succeeded.ShouldBe(Rows - BadRows);
        handler.SaveAllCalls.ShouldBe(0);
        handler.Saved.ShouldBeEmpty();

        // 回执列出全部 1 万行：50 行「失败」带原因，其余 9950 行「未导入」，行号连续
        var rows = Receipt(outcome, plan.Main.Name);
        rows.Count.ShouldBe(1 + Rows);
        rows.Skip(1).Select(row => row[^3]).ShouldBe(Enumerable.Range(0, Rows).Select(FileRow));
        rows.Skip(1).Where(row => row[^2] == "失败").Select(row => row[^3]).ShouldBe(_badIndexes.Select(FileRow));
        var untouched = rows.Skip(1).Where(row => row[^2] == "未导入").ToList();
        untouched.Count.ShouldBe(Rows - BadRows);
        untouched.Select(row => row[^1]).ShouldAllBe(reason => string.IsNullOrEmpty(reason));
    }

    [Fact]
    public async Task AllOrNothing_TenThousandCleanRows_SavesInASingleBatch()
    {
        var (plan, file) = await BuildFileAsync(Good);
        var handler = new FakeImportHandler(Object);

        var outcome = await RunAsync(ImportTestKit.Runner(handler), plan, file, ImportModes.AllOrNothing, dryRun: false, new FakeJobContext());

        outcome.Committed.ShouldBeTrue();
        outcome.Failed.ShouldBe(0);
        outcome.Receipt.ShouldBeNull();
        handler.SaveAllCalls.ShouldBe(1);
        handler.Saved.Count.ShouldBe(Rows);
    }

    [Fact]
    public async Task DryRun_TenThousandRowsWithFiftyErrors_ReportsSameErrorsWithoutSaving()
    {
        var (plan, file) = await BuildFileAsync(Row);
        var handler = new FakeImportHandler(Object);

        var outcome = await RunAsync(ImportTestKit.Runner(handler), plan, file, ImportModes.Partial, dryRun: true, new FakeJobContext());

        outcome.Committed.ShouldBeFalse();
        outcome.Failed.ShouldBe(BadRows);
        outcome.Succeeded.ShouldBe(Rows - BadRows);
        handler.Saved.ShouldBeEmpty();
        Receipt(outcome, plan.Main.Name).Skip(1).Select(row => row[^3]).ShouldBe(_badIndexes.Select(FileRow));
    }

    [Fact]
    public async Task Progress_IsReportedContinuouslyAndMonotonically_SoThePageNeverLooksStuck()
    {
        var (plan, file) = await BuildFileAsync(Row);
        var job = new FakeJobContext();

        await RunAsync(ImportTestKit.Runner(new FakeImportHandler(Object)), plan, file, ImportModes.Partial, dryRun: false, job);

        // 校验与落库各一遍，总量固定为行数的两倍；每处理一行上报一次（任务中心按时间间隔节流写库）
        job.Progress.ShouldAllBe(item => item.Total == Rows * 2);
        job.Progress[0].ShouldBe((0L, (long)Rows * 2));
        job.Progress[^1].Processed.ShouldBe(Rows + (Rows - BadRows)); // 有错误的行不落库，不计第二遍
        job.Progress.Count.ShouldBeGreaterThan(Rows);
        job.Progress.Select(item => item.Processed).ShouldBeInOrder();
    }

    [Fact]
    public async Task TooManyRows_IsRejectedUpFront_InsteadOfRunningForever()
    {
        var (plan, file) = await BuildFileAsync(Good);
        var handler = new FakeImportHandler(Object);

        var exception = await Should.ThrowAsync<JobFailedException>(
            () => RunAsync(ImportTestKit.Runner(handler), plan, file, ImportModes.Partial, dryRun: false, new FakeJobContext(), maxRows: Rows - 1));

        exception.Message.ShouldContain("too_many_rows");
        handler.Validated.ShouldBeEmpty();
        handler.Saved.ShouldBeEmpty();
    }
}
