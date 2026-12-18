namespace Platform.Kernel.ImportExport.Import;

/// <summary>当前用户可导入的业务对象。</summary>
public sealed record ImportObjectDto
{
    /// <summary>业务对象代码；显示名取资源键 <c>ui.{代码}.title</c>。</summary>
    public required string Code { get; init; }

    /// <summary>是否主从结构（模板含明细工作表）。</summary>
    public required bool HasDetails { get; init; }
}

/// <summary>提交导入后的任务：进度与结果在任务中心查看。</summary>
public sealed record ImportJobDto
{
    public required Guid TaskId { get; init; }
}

/// <summary>导入任务的结果摘要（任务中心 <c>result</c> 字段的 JSON，camelCase）。</summary>
public sealed record ImportResultDto
{
    public required string ObjectCode { get; init; }

    /// <summary><c>partial</c> / <c>all</c>。</summary>
    public required string Mode { get; init; }

    /// <summary>试导入：只校验不落库。</summary>
    public required bool DryRun { get; init; }

    public required int Total { get; init; }

    /// <summary>通过校验（试导入）或成功落库的行数。</summary>
    public required int Succeeded { get; init; }

    public required int Failed { get; init; }

    /// <summary>是否已落库。</summary>
    public required bool Committed { get; init; }
}

/// <summary>导入模板文件。</summary>
internal sealed record ImportTemplateFile(string FileName, byte[] Content);
