using System.Text.Json;
using BuildingBlocks.Errors;
using NSubstitute;
using Platform.Kernel.Errors;
using Platform.Kernel.Metadata.Lists;
using Platform.Kernel.Modularity;
using Platform.Kernel.MultiTenancy;
using Platform.Kernel.Permissions;
using Platform.Kernel.Schemas;

namespace Platform.Kernel.Metadata.UnitTests.Lists;

/// <summary>动态列表服务在访问数据库之前的判定：租户、对象是否登记、白名单校验（BE-010）。</summary>
public class DynamicListServiceTests
{
    private static CancellationToken CancellationToken => TestContext.Current.CancellationToken;

    [Theory]
    [InlineData(0, 20, 0, 0L)] // 第一页就是空的：总数 0
    [InlineData(0, 20, 7, 7L)] // 第一页不满
    [InlineData(40, 20, 3, 43L)] // 最后一页不满
    [InlineData(0, 20, 20, null)] // 满页：后面可能还有，要计数
    [InlineData(40, 20, 0, null)] // 超出范围的空页：真实总数未知，要计数
    public void TotalFromPage_DerivesTotalOnlyWhenThePageProvesIt(long offset, int pageSize, int rows, long? expected)
    {
        DynamicListService.TotalFromPage(offset, pageSize, rows).ShouldBe(expected);
    }

    [Fact]
    public async Task GetSchema_KnownObject_ReturnsSchemaFromFieldSet()
    {
        var schema = await CreateService().GetSchemaAsync(ListTestFields.ObjectCode, CancellationToken);

        schema.IsSuccess.ShouldBeTrue();
        schema.Value.Fields.Count.ShouldBe(ListTestFields.Schema().Fields.Count);
    }

    [Fact]
    public async Task GetSchema_UnknownObject_ReturnsNotFound()
    {
        var schema = await CreateService().GetSchemaAsync("basedata.nothing", CancellationToken);

        schema.Error.Code.ShouldBe(CommonErrors.NotFound);
    }

    [Fact]
    public async Task Calls_WithoutTenant_ReturnSessionExpired()
    {
        var service = CreateService(withTenant: false);

        (await service.GetSchemaAsync(ListTestFields.ObjectCode, CancellationToken)).Error.Code.ShouldBe(AuthErrors.SessionExpired);
        (await service.QueryAsync(ListTestFields.ObjectCode, new ListQueryRequest(), CancellationToken)).Error.Code.ShouldBe(AuthErrors.SessionExpired);
    }

    [Fact]
    public async Task Query_UnknownObject_ReturnsNotFound()
    {
        var result = await CreateService().QueryAsync("basedata.nothing", new ListQueryRequest(), CancellationToken);

        result.Error.Code.ShouldBe(CommonErrors.NotFound);
    }

    public static TheoryData<string> InvalidRequests() =>
    [
        """{ "filters": [{ "field": "nothing", "operator": "eq", "value": "x" }] }""",
        """{ "filters": [{ "field": "ext.hidden", "operator": "eq", "value": "x" }] }""",
        """{ "filters": [{ "field": "ext.list_only", "operator": "eq", "value": "x" }] }""",
        """{ "filters": [{ "field": "code", "operator": "gt", "value": "x" }] }""",
        """{ "filters": [{ "field": "code", "operator": "eq", "value": 1 }] }""",
        """{ "filters": [{ "field": "code", "operator": "eq" }] }""",
        """{ "filters": [{ "field": "qty", "operator": "eq", "value": 1.5 }] }""",
        """{ "filters": [{ "field": "price", "operator": "eq", "value": "1e3" }] }""",
        """{ "filters": [{ "field": "supplyDate", "operator": "eq", "value": "2026-02-30" }] }""",
        """{ "filters": [{ "field": "createdAt", "operator": "gte", "value": "2026-12-01T08:00:00" }] }""",
        """{ "filters": [{ "field": "status", "operator": "eq", "value": "zzz" }] }""",
        """{ "filters": [{ "field": "code", "operator": "in", "value": [] }] }""",
        """{ "filters": [{ "field": "qty", "operator": "between", "value": [1] }] }""",
        """{ "filters": [{ "field": "code", "operator": "isEmpty", "value": "x" }] }""",
        """{ "sort": [{ "field": "tags", "direction": "asc" }] }""",
        """{ "sort": [{ "field": "ext.hidden", "direction": "asc" }] }""",
        """{ "page": 0 }""",
        """{ "pageSize": 201 }""",
        """{ "pageSize": 0 }""",
    ];

    [Theory]
    [MemberData(nameof(InvalidRequests))]
    public async Task Query_OutsideWhitelist_ReturnsRequestInvalid(string json)
    {
        var request = JsonSerializer.Deserialize<ListQueryRequest>(json, SchemaJson.Options)!;

        var result = await CreateService().QueryAsync(ListTestFields.ObjectCode, request, CancellationToken);

        result.IsFailure.ShouldBeTrue();
        result.Error.Code.ShouldBe(CommonErrors.RequestInvalid);
        result.Error.Detail.ShouldNotBeNullOrWhiteSpace();
    }

    private static DynamicListService CreateService(bool withTenant = true)
    {
        var fieldProvider = Substitute.For<IObjectFieldProvider>();
        fieldProvider.GetAsync(ListTestFields.ObjectCode, Arg.Any<CancellationToken>()).Returns(ListTestFields.Create());

        var fieldAccess = Substitute.For<IFieldAccessProvider>();
        fieldAccess.GetAsync(Arg.Any<string>(), Arg.Any<CancellationToken>()).Returns(FieldAccess.Unrestricted);

        var registry = Substitute.For<IBusinessObjectRegistry>();
        registry.Find(ListTestFields.ObjectCode).Returns(new BusinessObjectDefinition(ListTestFields.ObjectCode, ListTestFields.TableName));

        var services = Substitute.For<IServiceProvider>();
        return new DynamicListService(fieldProvider, fieldAccess, registry, new FakeTenantContext(withTenant ? Guid.CreateVersion7() : null), new ListTotalCache(TimeProvider.System), services);
    }

    private sealed class FakeTenantContext(Guid? tenantId) : ITenantContext
    {
        public Guid? TenantId { get; } = tenantId;

        public Guid? UserId => null;
    }
}
