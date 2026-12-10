namespace Platform.Kernel.Web.UnitTests;

public class LocaleResourcesTests
{
    [Fact]
    public void LoadEmbedded_ContainsAllKeysFromFrontendLocales()
    {
        var texts = LocaleResources.LoadEmbedded();

        // 导出表头、枚举、通用值与错误文案都来自同一批前端资源文件（ADR 0016 #8）
        texts.Find("field.basedata.material.code").ShouldBe("物料编码");
        texts.Find("enum.basedata.material_status.active").ShouldBe("启用");
        texts.Find("common.value.yes").ShouldBe("是");
        texts.Find("error.common.server.error").ShouldNotBeNull();
        texts.Keys.Count.ShouldBeGreaterThan(ErrorMessageCatalog.LoadEmbedded().Keys.Count);
    }

    [Fact]
    public void Text_UnknownKey_ReturnsKey()
    {
        var texts = new LocaleResources(new Dictionary<string, string> { ["ui.a.b"] = "甲" });

        texts.Text("ui.a.b").ShouldBe("甲");
        texts.Text("ui.x.y").ShouldBe("ui.x.y");
        texts.Find("ui.x.y").ShouldBeNull();
    }
}
