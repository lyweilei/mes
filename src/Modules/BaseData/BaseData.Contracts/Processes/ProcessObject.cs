namespace BaseData.Contracts.Processes;

/// <summary>工序业务对象（PRD F-B04）。</summary>
public static class ProcessObject
{
    public const string Code = "basedata.process";

    public const string TableName = "basedata.process";
}

/// <summary>工序「报工权限」子表的行对象（每行引用一个用户；没有行即「所有」用户可报工）。</summary>
public static class ProcessReportUserObject
{
    public const string Code = "basedata.process_report_user";

    public const string TableName = "basedata.process_report_user";
}

/// <summary>工序「不良品项」子表的行对象（每行引用一个不良品项）。</summary>
public static class ProcessDefectItemObject
{
    public const string Code = "basedata.process_defect_item";

    public const string TableName = "basedata.process_defect_item";
}
