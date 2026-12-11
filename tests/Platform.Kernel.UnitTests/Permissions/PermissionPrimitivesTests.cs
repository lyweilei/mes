using Platform.Kernel.Forms;
using Platform.Kernel.Metadata;
using Platform.Kernel.Modularity;
using Platform.Kernel.Permissions;
using Platform.Kernel.Schemas;

namespace Platform.Kernel.UnitTests.Permissions;

public class PermissionPrimitivesTests
{
    private static readonly ObjectFieldSet _fields = new(
        "basedata.material",
        "r-1",
        [
            new ObjectField { Key = "code", Source = FieldSource.System, Type = FieldType.Text },
            new ObjectField { Key = "name", Source = FieldSource.System, Type = FieldType.Text },
            new ObjectField { Key = "ext.color", Source = FieldSource.Custom, Type = FieldType.Text },
        ]);

    [Fact]
    public void EffectivePermissions_AdminHasEverything_OthersOnlyTheirCodes()
    {
        new EffectivePermissions(true, new HashSet<string>()).Has("any.thing").ShouldBeTrue();
        var user = new EffectivePermissions(false, new HashSet<string> { "a.b.view" });
        user.Has("a.b.view").ShouldBeTrue();
        user.Has("a.b.create").ShouldBeFalse();
        EffectivePermissions.None.Has("a.b.view").ShouldBeFalse();
    }

    [Fact]
    public void FieldAccess_Unrestricted_ReturnsSameFieldSet()
    {
        _fields.Apply(FieldAccess.Unrestricted).ShouldBeSameAs(_fields);
    }

    [Fact]
    public void FieldAccess_HiddenFieldsAreRemoved_ReadonlyFieldsAreMarked()
    {
        var access = new FieldAccess(new Dictionary<string, FieldAccessKind>
        {
            ["name"] = FieldAccessKind.Hidden,
            ["ext.color"] = FieldAccessKind.ReadOnly,
        });

        var applied = _fields.Apply(access);

        applied.Fields.Select(field => field.Key).ShouldBe(["code", "ext.color"]);
        applied.Fields.Single(field => field.Key == "ext.color").ReadOnlyByPermission.ShouldBeTrue();
        applied.Fields.Single(field => field.Key == "code").ReadOnlyByPermission.ShouldBeFalse();
        applied.Revision.ShouldBe(_fields.Revision);
    }

    [Fact]
    public void FormSchema_MarksPermissionReadonlyFieldsReadonly()
    {
        var applied = _fields.Apply(new FieldAccess(new Dictionary<string, FieldAccessKind> { ["name"] = FieldAccessKind.ReadOnly }));

        var schema = FormSchemaBuilder.Build(applied, FormMode.Create);

        schema.Fields.Single(field => field.Key == "name").Readonly.ShouldBe(true);
        schema.Fields.Single(field => field.Key == "code").Readonly.ShouldBeNull();
    }

    [Fact]
    public void MenuTree_FiltersByPermission_AndDropsEmptyDirectories()
    {
        var menus = new[]
        {
            new MenuDefinition("basedata.root", null, null, null, 1),
            new MenuDefinition("basedata.material", "basedata.root", "/material", "basedata.material.view", 1),
            new MenuDefinition("basedata.user", "basedata.root", "/user", "basedata.user.view", 2),
            new MenuDefinition("basedata.home", null, "/home", null, 3),
        };

        MenuTree.Build(menus, new EffectivePermissions(false, new HashSet<string> { "basedata.user.view" }))
            .SelectMany(node => new[] { node.Code }.Concat(node.Children.Select(child => child.Code)))
            .ShouldBe(["basedata.root", "basedata.user", "basedata.home"]);

        MenuTree.Build(menus, EffectivePermissions.None).Select(node => node.Code).ShouldBe(["basedata.home"]);
        MenuTree.Build(menus, new EffectivePermissions(true, new HashSet<string>())).SelectMany(node => node.Children).Count().ShouldBe(2);
    }

    [Fact]
    public void PresetRoles_NameKeysAreDerivedFromKeys()
    {
        PresetRoles.All.ShouldBe(["admin", "process_engineer", "shop_supervisor", "shop_worker"]);
        PresetRoles.NameKey(PresetRoles.ShopWorker).ShouldBe("enum.kernel.preset_role.shop_worker");
    }
}
