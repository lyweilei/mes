using BuildingBlocks.Errors;

namespace Platform.Kernel.ImportExport;

/// <summary>导出错误码（docs/standards/04 §5 kernel）。</summary>
public static class ExportErrors
{
    /// <summary>
    /// 结果行数超过同步导出上限（列表 Schema <c>export.syncMaxRows</c>）。任务中心（BE-301）上线前不做异步导出，
    /// 提示用户缩小筛选范围（ADR 0016 #5）。参数：<c>max</c>。
    /// </summary>
    public static readonly ErrorCode TooManyRows = new("kernel.export.too_many_rows", ErrorKind.BusinessRule);
}
