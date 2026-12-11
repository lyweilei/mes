using BuildingBlocks.Errors;

namespace Platform.Kernel.Errors;

/// <summary>权限错误码（docs/standards/04 §5 perm）。</summary>
public static class PermErrors
{
    /// <summary>没有执行该操作的权限；框架返回的 403 一律映射为它。</summary>
    public static readonly ErrorCode FunctionDenied = new("perm.function.denied", ErrorKind.Forbidden);

    /// <summary>字段没有修改权限。参数：<c>field</c>。</summary>
    public static readonly ErrorCode FieldReadonly = new("perm.field.readonly", ErrorKind.BusinessRule);

    /// <summary>预置角色不能修改、删除，也不能增减成员；可复制后修改。</summary>
    public static readonly ErrorCode PresetRoleReadonly = new("perm.role.preset_readonly", ErrorKind.BusinessRule);

    /// <summary>参数：<c>name</c>。</summary>
    public static readonly ErrorCode RoleNameDuplicated = new("perm.role.name_duplicated", ErrorKind.BusinessRule);
}
