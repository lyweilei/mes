using System.Data;
using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Nodes;
using MiniExcelLib;
using MiniExcelLib.OpenXml;

namespace BaseData.IntegrationTests;

/// <summary>物料、BOM 导入适配（BE-304，F-K09）：引用列按编码 / 名称解析，BOM 表头 + 明细用 BOM 编码关联，落库复用新建用例。</summary>
public class ImportApiTests(BaseDataHostFixture fixture)
{
    private const string Import = "/api/kernel/imports/objects";
    private const string Jobs = "/api/kernel/jobs";
    private const string Materials = "/api/basedata/materials";
    private const string Boms = "/api/basedata/boms";

    private const string PerfSkipReason = "NF-03 性能验收默认跳过（约 5 分钟，拖慢常规 CI）：设 MES_RUN_PERF=1 执行，由 perf-baseline 工作流运行";

    /// <summary>是否开启性能验收，与 Performance.Tests 的开关一致。</summary>
    public static bool PerfEnabled => Environment.GetEnvironmentVariable("MES_RUN_PERF") == "1";

    private static CancellationToken CancellationToken => TestContext.Current.CancellationToken;

    private static readonly string[] _rejectedAccounts = ["imp-u3", "imp-u4"];

    [Fact]
    public async Task ImportMaterials_ResolvesUnitByNameAndCategoryByCode_AndReportsBadRows()
    {
        using var client = fixture.CreateClient();
        await MaterialTestData.UnitAsync(client, CancellationToken);

        var file = Workbook(
            ("物料", ["物料编码*", "物料名称*", "物料属性*", "计量单位*", "状态"], [
                ["IMP-001", "支架", "自制件", "个", "启用"],
                ["IMP-002", "垫片", "外购件", "PCS", null],
                ["IMP-003", "找不到单位", "外购件", "不存在", null],
                ["IMP-001", "重复编码", "外购件", "个", null],
            ]));

        var result = await RunAsync(client, "basedata.material", file, "partial", dryRun: false);

        result.GetProperty("total").GetInt32().ShouldBe(4);
        result.GetProperty("succeeded").GetInt32().ShouldBe(2);
        result.GetProperty("failed").GetInt32().ShouldBe(2);

        var list = await QueryAsync(client, Materials);
        list!["items"]!.AsArray().Select(item => item!["values"]!["code"]!.GetValue<string>()).Order().ToArray().ShouldBe(["IMP-001", "IMP-002"]);
    }

    [Fact]
    public async Task ImportMaterials_AllMode_RollsBackWholeBatchOnAnyFailure()
    {
        using var client = fixture.CreateClient();
        await MaterialTestData.UnitAsync(client, CancellationToken);

        var file = Workbook(
            ("物料", ["物料编码*", "物料名称*", "物料属性*", "计量单位*"], [
                ["ALL-001", "好的", "自制件", "个"],
                ["ALL-002", "坏的", "自制件", "不存在"],
            ]));

        var result = await RunAsync(client, "basedata.material", file, "all", dryRun: false);

        result.GetProperty("committed").GetBoolean().ShouldBeFalse();
        var list = await QueryAsync(client, Materials);
        list!["items"]!.AsArray().ShouldBeEmpty();
    }

    [Fact]
    public async Task ImportBoms_HeaderAndLines_AreLinkedByBomCode()
    {
        using var client = fixture.CreateClient();
        await MaterialTestData.UnitAsync(client, CancellationToken);
        await RunAsync(
            client,
            "basedata.material",
            Workbook(("物料", ["物料编码*", "物料名称*", "物料属性*", "计量单位*"], [
                ["FG-1", "成品", "自制件", "个"],
                ["RM-1", "原料一", "外购件", "个"],
                ["RM-2", "原料二", "外购件", "个"],
            ])),
            "all",
            dryRun: false);

        // 导入的物料为草稿（状态只经状态机流转），BOM 只能引用启用的物料：逐个启用
        var imported = (await QueryAsync(client, Materials))["items"]!.AsArray();
        foreach (var code in new[] { "FG-1", "RM-1", "RM-2" })
        {
            var found = imported.Single(item => item!["values"]!["code"]!.GetValue<string>() == code)!;
            await MaterialTestData.FireAsync(client, found["id"]!.GetValue<Guid>(), "enable", CancellationToken);
        }

        var file = Workbook(
            ("BOM", ["BOM 编码*", "父项物料*"], [["BOM-1", "FG-1"], ["BOM-2", "不存在的物料"]]),
            ("明细", ["BOM 编码*", "子项物料*", "用量*"], [["BOM-1", "RM-1", "2"], ["BOM-1", "RM-2", "1.5"], ["BOM-2", "RM-1", "1"]]));

        var result = await RunAsync(client, "basedata.bom", file, "partial", dryRun: false);

        result.GetProperty("succeeded").GetInt32().ShouldBe(1);
        result.GetProperty("failed").GetInt32().ShouldBe(1);
        var list = await QueryAsync(client, Boms);
        var bom = list!["items"]!.AsArray().ShouldHaveSingleItem()!;
        bom["values"]!["code"]!.GetValue<string>().ShouldBe("BOM-1");
        bom["values"]!["status"]!.GetValue<string>().ShouldBe("draft");

        var detail = await client.GetFromJsonAsync<JsonObject>($"{Boms}/{bom["id"]!.GetValue<Guid>()}", CancellationToken);
        detail!["values"]!["lines"]!.AsArray().Count.ShouldBe(2);
    }

    [Fact]
    public async Task ImportUsers_ResolvesSeveralDepartmentsByCodeOrName_AndReportsBadRows()
    {
        using var client = fixture.CreateClient();
        await CreateDepartmentAsync(client, "D-IMP-1", "装配部");
        await CreateDepartmentAsync(client, "D-IMP-2", "机加部");
        var occupied = UniquePhone();
        await UserTestApi.CreateAsync(client, "u-occupied", "已有", occupied, CancellationToken);

        var file = Workbook(
            ("用户", ["账号*", "姓名*", "手机号*", "所属部门", "状态"], [
                ["imp-u1", "张三", UniquePhone(), "D-IMP-1、机加部", "启用"],
                ["imp-u2", "李四", UniquePhone(), null, "停用"],
                ["imp-u3", "王五", UniquePhone(), "不存在的部门", null],
                ["imp-u4", "赵六", occupied, null, null],
            ]));

        var result = await RunAsync(client, "basedata.user", file, "partial", dryRun: false);

        result.GetProperty("total").GetInt32().ShouldBe(4);
        result.GetProperty("succeeded").GetInt32().ShouldBe(2);
        result.GetProperty("failed").GetInt32().ShouldBe(2);

        var users = await UserTestApi.QueryAsync(client, CancellationToken, UserTestApi.Filter("account", "eq", "imp-u1"));
        var imported = users.ShouldHaveSingleItem();
        imported["departmentIds"]!.AsArray().Count.ShouldBe(2);
        imported["status"]!.GetValue<string>().ShouldBe("active");

        var stopped = (await UserTestApi.QueryAsync(client, CancellationToken, UserTestApi.Filter("account", "eq", "imp-u2"))).ShouldHaveSingleItem();
        stopped["status"]!.GetValue<string>().ShouldBe("disabled");
        (await UserTestApi.QueryAsync(client, CancellationToken, UserTestApi.Filter("account", "in", _rejectedAccounts))).ShouldBeEmpty();
    }

    [Fact]
    public async Task ImportUsers_PartialMode_RejectedRowIsNotSavedWithALaterRow()
    {
        var tenantId = Guid.CreateVersion7();
        using var client = fixture.CreateClient(tenantId);
        fixture.SetUserLimit(tenantId, 1);
        await UserTestApi.CreateAsync(client, "q-seat", "占名额", UniquePhone(), CancellationToken);

        // 名额已满：启用的行被拒绝；紧随其后的停用行不占名额，保存时不能把被拒绝的行一并写入
        var file = Workbook(
            ("用户", ["账号*", "姓名*", "手机号*", "所属部门", "状态"], [
                ["q-full", "被拒", UniquePhone(), null, "启用"],
                ["q-off", "停用", UniquePhone(), null, "停用"],
            ]));

        var result = await RunAsync(client, "basedata.user", file, "partial", dryRun: false);

        result.GetProperty("succeeded").GetInt32().ShouldBe(1);
        (await UserTestApi.QueryAsync(client, CancellationToken, UserTestApi.Filter("account", "eq", "q-off"))).ShouldHaveSingleItem();
        (await UserTestApi.QueryAsync(client, CancellationToken, UserTestApi.Filter("account", "eq", "q-full"))).ShouldBeEmpty();
    }

    [Fact]
    public async Task ImportUsers_AllMode_RollsBackBatch_AndReleasesThePhoneNumbers()
    {
        using var client = fixture.CreateClient();
        var phone = UniquePhone();
        var failing = Workbook(
            ("用户", ["账号*", "姓名*", "手机号*", "所属部门"], [
                ["all-u1", "好的", phone, null],
                ["all-u2", "坏的", UniquePhone(), "不存在的部门"],
            ]));

        var result = await RunAsync(client, "basedata.user", failing, "all", dryRun: false);

        result.GetProperty("committed").GetBoolean().ShouldBeFalse();
        (await UserTestApi.QueryAsync(client, CancellationToken, UserTestApi.Filter("account", "eq", "all-u1"))).ShouldBeEmpty();

        // 手机号没有被失败的整批占住：同一个号码再导入一次能成功
        var retry = Workbook(("用户", ["账号*", "姓名*", "手机号*"], [["all-u1", "好的", phone]]));
        var second = await RunAsync(client, "basedata.user", retry, "all", dryRun: false);
        second.GetProperty("committed").GetBoolean().ShouldBeTrue();
    }

    private static string UniquePhone() => "1" + Random.Shared.NextInt64(1_000_000_000, 9_999_999_999).ToString(CultureInfo.InvariantCulture);

    private static async Task CreateDepartmentAsync(HttpClient client, string code, string name)
    {
        using var response = await client.PostAsJsonAsync("/api/basedata/departments", new { values = new { code, name } }, CancellationToken);
        response.StatusCode.ShouldBe(HttpStatusCode.Created, await response.Content.ReadAsStringAsync(CancellationToken));
    }

    [Fact(Skip = PerfSkipReason, SkipType = typeof(ImportApiTests), SkipUnless = nameof(PerfEnabled))]
    public async Task ImportMaterials_TenThousandRows_FinishesWithinFiveMinutes()
    {
        using var client = fixture.CreateClient();
        await MaterialTestData.UnitAsync(client, CancellationToken);

        var rows = Enumerable.Range(1, 10_000).Select(index => (string?[])[$"BULK-{index:D5}", $"物料{index}", "外购件", "个"]).ToList();
        var file = Workbook(("物料", ["物料编码*", "物料名称*", "物料属性*", "计量单位*"], rows));

        var started = TimeProvider.System.GetTimestamp();
        var result = await RunAsync(client, "basedata.material", file, "partial", dryRun: false, TimeSpan.FromMinutes(5));
        TimeProvider.System.GetElapsedTime(started).ShouldBeLessThan(TimeSpan.FromMinutes(5)); // NF-03

        result.GetProperty("succeeded").GetInt32().ShouldBe(10_000);
    }

    private static async Task<JsonObject> QueryAsync(HttpClient client, string resource)
    {
        using var response = await client.PostAsJsonAsync($"{resource}/query", new { }, CancellationToken);
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<JsonObject>(CancellationToken))!;
    }

    private static async Task<JsonElement> RunAsync(HttpClient client, string objectCode, byte[] file, string mode, bool dryRun, TimeSpan? timeout = null)
    {
        using var form = new MultipartFormDataContent();
        var content = new ByteArrayContent(file);
        content.Headers.ContentType = new MediaTypeHeaderValue("application/vnd.openxmlformats-officedocument.spreadsheetml.sheet");
        form.Add(content, "file", "import.xlsx");
        form.Add(new StringContent(mode), "mode");
        form.Add(new StringContent(dryRun ? "true" : "false"), "dryRun");

        using var response = await client.PostAsync(new Uri($"{Import}/{objectCode}", UriKind.Relative), form, CancellationToken);
        response.StatusCode.ShouldBe(HttpStatusCode.Accepted, await response.Content.ReadAsStringAsync(CancellationToken));
        var taskId = (await response.Content.ReadFromJsonAsync<JsonElement>(CancellationToken)).GetProperty("taskId").GetGuid();

        var deadline = TimeProvider.System.GetUtcNow().Add(timeout ?? TimeSpan.FromSeconds(60));
        while (true)
        {
            var task = await client.GetFromJsonAsync<JsonElement>($"{Jobs}/{taskId}", CancellationToken);
            if (task.GetProperty("status").GetString() is "succeeded" or "failed" or "cancelled")
            {
                task.GetProperty("status").GetString().ShouldBe("succeeded", task.ToString());
                return JsonDocument.Parse(task.GetProperty("result").GetString()!).RootElement.Clone();
            }

            (TimeProvider.System.GetUtcNow() < deadline).ShouldBeTrue("导入任务超时");
            await Task.Delay(100, CancellationToken);
        }
    }

    private static byte[] Workbook(params (string Name, string[] Headers, IEnumerable<string?[]> Rows)[] sheets)
    {
        var tables = new Dictionary<string, object>(StringComparer.Ordinal);
        try
        {
            foreach (var (name, headers, rows) in sheets)
            {
                var table = new DataTable(name) { Locale = CultureInfo.InvariantCulture };
                foreach (var header in headers)
                {
                    table.Columns.Add(new DataColumn(header, typeof(string)));
                }

                foreach (var row in rows)
                {
                    table.Rows.Add([.. row.Select(cell => (object?)cell ?? DBNull.Value)]);
                }

                tables[name] = table;
            }

            using var stream = new MemoryStream();
            MiniExcelV2.Exporters.GetOpenXmlExporter().Export(stream, tables, true, "Sheet1", (OpenXmlConfiguration)null!);
            return stream.ToArray();
        }
        finally
        {
            foreach (var table in tables.Values.OfType<DataTable>())
            {
                table.Dispose();
            }
        }
    }
}
