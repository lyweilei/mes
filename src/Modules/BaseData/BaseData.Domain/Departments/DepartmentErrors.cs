using BuildingBlocks.Errors;

namespace BaseData.Domain.Departments;

/// <summary>部门的错误码（docs/standards/04 §5 basedata）。</summary>
public static class DepartmentErrors
{
    public static readonly ErrorCode CircularParent = new("basedata.department.circular_parent", ErrorKind.BusinessRule);

    public static readonly ErrorCode HasChildren = new("basedata.department.has_children", ErrorKind.BusinessRule);
}
