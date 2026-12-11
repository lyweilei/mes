using Platform.Kernel.Modularity;

namespace Platform.Kernel.UnitTests.Modularity;

public class MenuTreeTests
{
    [Fact]
    public void Build_NestsChildrenUnderParentsAndSortsByOrderThenCode()
    {
        var tree = MenuTree.Build(
        [
            new MenuDefinition("basedata.material", "basedata.root", "/basedata/material", null, 2),
            new MenuDefinition("basedata.unit", "basedata.root", "/basedata/unit", null, 1),
            new MenuDefinition("basedata.bom", "basedata.root", "/basedata/bom", null, 2),
            new MenuDefinition("production.root", null, "/production", null, 2),
            new MenuDefinition("basedata.root", null, null, null, 1),
        ]);

        tree.Select(node => node.Code).ShouldBe(["basedata.root", "production.root"]);
        var basedata = tree[0];
        basedata.TitleKey.ShouldBe("menu.basedata.root");
        basedata.Route.ShouldBeNull();
        basedata.Children.Select(node => node.Code).ShouldBe(["basedata.unit", "basedata.bom", "basedata.material"]);
        basedata.Children[0].Route.ShouldBe("/basedata/unit");
        basedata.Children[0].Children.ShouldBeEmpty();
    }

    [Fact]
    public void Build_DropsDirectoriesWithoutRouteOrChildren()
    {
        var tree = MenuTree.Build(
        [
            new MenuDefinition("basedata.root", null, null, null, 1),
            new MenuDefinition("basedata.empty", "basedata.root", null, null, 1),
        ]);

        tree.ShouldBeEmpty();
    }

    [Fact]
    public void Build_WithNoMenus_ReturnsEmpty() => MenuTree.Build([]).ShouldBeEmpty();
}
