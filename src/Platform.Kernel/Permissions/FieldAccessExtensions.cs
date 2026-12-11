using Platform.Kernel.Metadata;

namespace Platform.Kernel.Permissions;

/// <summary>把字段权限（F-K07）作用到字段清单上：表单、列表、导出、保存校验都从字段清单取字段，所以在这里生效一次即处处生效。</summary>
public static class FieldAccessExtensions
{
    /// <summary>
    /// 隐藏的字段从清单中拿掉（接口不返回、不接受，提交它按「不认识的字段」返回 <c>perm.field.readonly</c>）；
    /// 只读的字段标为 <see cref="ObjectField.ReadOnlyByPermission"/>（表单中只读，值与原值不同的提交被拒绝）。
    /// </summary>
    public static ObjectFieldSet Apply(this ObjectFieldSet fieldSet, FieldAccess access)
    {
        ArgumentNullException.ThrowIfNull(fieldSet);
        ArgumentNullException.ThrowIfNull(access);

        if (access.Restrictions.Count == 0)
        {
            return fieldSet;
        }

        return fieldSet with
        {
            Fields =
            [
                .. fieldSet.Fields
                    .Where(field => !access.IsHidden(field.Key))
                    .Select(field => access.Of(field.Key) == FieldAccessKind.ReadOnly ? field with { ReadOnlyByPermission = true } : field),
            ],
        };
    }
}
