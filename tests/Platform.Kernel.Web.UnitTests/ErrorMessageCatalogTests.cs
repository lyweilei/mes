namespace Platform.Kernel.Web.UnitTests;

public class ErrorMessageCatalogTests
{
    private static readonly ErrorMessageCatalog _catalog = new(new Dictionary<string, string>
    {
        ["error.a.b.c"] = "已用 {used} / 购买 {purchased}",
        ["error.a.b.plain"] = "没有占位符",
    });

    [Fact]
    public void Render_ReplacesNamedPlaceholders() =>
        _catalog.Render("error.a.b.c", new Dictionary<string, object?> { ["used"] = 10, ["purchased"] = 20 }).ShouldBe("已用 10 / 购买 20");

    [Fact]
    public void Render_KeepsPlaceholdersWithoutArgs() =>
        _catalog.Render("error.a.b.c", new Dictionary<string, object?> { ["used"] = 10 }).ShouldBe("已用 10 / 购买 {purchased}");

    [Fact]
    public void Render_UnknownKey_ReturnsKey() =>
        _catalog.Render("error.x.y.z", null).ShouldBe("error.x.y.z");

    [Fact]
    public void LoadEmbedded_ContainsOnlyErrorKeysFromFrontendLocales()
    {
        var catalog = ErrorMessageCatalog.LoadEmbedded();

        catalog.Keys.ShouldAllBe(key => key.StartsWith("error.", StringComparison.Ordinal));
        catalog.Contains("error.common.server.error").ShouldBeTrue();
        catalog.Contains("error.auth.session.expired").ShouldBeTrue();
    }

    [Theory]
    [InlineData(400, "common.request.invalid")]
    [InlineData(401, "auth.session.expired")]
    [InlineData(403, "perm.function.denied")]
    [InlineData(404, "common.resource.not_found")]
    [InlineData(405, "common.request.invalid")]
    [InlineData(409, "common.concurrency.conflict")]
    [InlineData(415, "common.request.invalid")]
    [InlineData(429, "common.request.rate_limited")]
    [InlineData(500, "common.server.error")]
    [InlineData(502, "common.dependency.unavailable")]
    [InlineData(503, "common.dependency.unavailable")]
    public void ForStatusCode_MapsFrameworkStatusToErrorCode(int status, string expected) =>
        ErrorStatusCodes.ForStatusCode(status).Code.ShouldBe(expected);
}
