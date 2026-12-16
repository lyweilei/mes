using BuildingBlocks.Errors;

namespace Platform.Kernel.Metadata;

/// <summary>元数据 / 自定义字段错误码（docs/standards/04 §5 kernel）。</summary>
public static class MetadataErrors
{
    /// <summary>字段编码已存在（含已删除字段的编码：删除后编码不复用，ADR 0009）。参数：<c>code</c>。</summary>
    public static readonly ErrorCode CodeDuplicated = new("kernel.field.code_duplicated", ErrorKind.BusinessRule);

    /// <summary>列表视图名称重复（公共视图在对象内、个人视图在本人名下唯一）。参数：<c>name</c>。</summary>
    public static readonly ErrorCode ListViewNameDuplicated = new("kernel.list_view.name_duplicated", ErrorKind.BusinessRule);

    /// <summary>表单名称重复（对象内唯一）。参数：<c>name</c>。</summary>
    public static readonly ErrorCode FormNameDuplicated = new("kernel.form.name_duplicated", ErrorKind.BusinessRule);

    /// <summary>角色已属于该对象的另一套表单（一个角色在一个对象下只能用一套表单）。参数：<c>form</c> 为那套表单的名称。</summary>
    public static readonly ErrorCode FormRoleConflict = new("kernel.form.role_conflict", ErrorKind.BusinessRule);

    /// <summary>字段类型创建后不能修改（F-K01 规则 2）。</summary>
    public static readonly ErrorCode TypeImmutable = new("kernel.field.type_immutable", ErrorKind.BusinessRule);

    /// <summary>预置字段不能删除，也不能通过自定义字段接口修改（F-K01 规则 1）。</summary>
    public static readonly ErrorCode SystemFieldReadonly = new("kernel.field.system_field_readonly", ErrorKind.BusinessRule);

    /// <summary>该业务对象不开放自定义字段（如选择器子表的行对象，ADR 0064 #2）。</summary>
    public static readonly ErrorCode CustomFieldsDisabled = new("kernel.field.custom_disabled", ErrorKind.BusinessRule);

    /// <summary>选项不能删除，只能停用（已有数据仍引用它）。参数：<c>option</c>。</summary>
    public static readonly ErrorCode OptionUndeletable = new("kernel.field.option_undeletable", ErrorKind.BusinessRule);
}
