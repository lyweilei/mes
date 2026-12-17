using System.Globalization;
using BuildingBlocks.Errors;
using Microsoft.Extensions.Options;
using Platform.Kernel.Attachments;
using Platform.Kernel.Errors;
using Platform.Kernel.Forms;
using Platform.Kernel.Importing;
using Platform.Kernel.Jobs;
using Platform.Kernel.Metadata;
using Platform.Kernel.Modularity;
using Platform.Kernel.MultiTenancy;
using Platform.Kernel.Permissions;
using Platform.Kernel.Schemas;
using Platform.Kernel.Web;

using FieldError = BuildingBlocks.Errors.FieldError;

namespace Platform.Kernel.ImportExport.Import;

/// <summary>
/// 导入用例（F-K09，BE-303）：可导入对象清单、下载模板、上传文件并提交后台导入任务（任务中心）。
/// 准入：登录、对象已声明导入且注册了处理器、持有对象声明的导入权限（权限随对象而不同，不能写在路由上）。Scoped。
/// </summary>
internal sealed class ImportService(
    ImportCatalog catalog,
    IEnumerable<IImportHandler> handlers,
    IPermissionService permissions,
    ITenantContext tenantContext,
    IBusinessObjectRegistry registry,
    IObjectFieldProvider fieldProvider,
    IFieldAccessProvider fieldAccess,
    IFormLayoutProvider layouts,
    IJobCenter jobs,
    IObjectStorage storage,
    LocaleResources texts,
    IOptions<ImportExportOptions> options)
{
    /// <summary>上传文件的对象键前缀；任务结束后删除。</summary>
    public static string SourceKey(Guid tenantId, Guid fileId) => $"imports/{tenantId:N}/{fileId:N}/source";

    private ImportExportOptions Options => options.Value;

    /// <summary>当前用户可导入的对象。</summary>
    public async Task<Result<IReadOnlyList<ImportObjectDto>>> ListObjectsAsync(CancellationToken cancellationToken)
    {
        if (!tenantContext.IsResolved || tenantContext.UserId is null)
        {
            return AuthErrors.SessionExpired;
        }

        var effective = await permissions.GetAsync(cancellationToken).ConfigureAwait(false);
        return Result.Ok<IReadOnlyList<ImportObjectDto>>(
        [
            .. catalog.All
                .Where(item => handlers.Any(handler => handler.ObjectCode == item.ObjectCode))
                .Where(item => item.ImportPermission is null || effective.Has(item.ImportPermission))
                .Select(item => new ImportObjectDto { Code = item.ObjectCode, HasDetails = registry.Find(item.ObjectCode)?.Details.Count > 0 }),
        ]);
    }

    /// <summary>准入检查；通过返回对象声明。</summary>
    public async Task<Result<ImportObjectDefinition>> AuthorizeAsync(string? objectCode, CancellationToken cancellationToken)
    {
        if (!tenantContext.IsResolved || tenantContext.UserId is null)
        {
            return AuthErrors.SessionExpired;
        }

        if (catalog.Find(objectCode) is not { } definition || !handlers.Any(handler => handler.ObjectCode == definition.ObjectCode))
        {
            return ImportErrors.ObjectNotImportable;
        }

        if (definition.ImportPermission is { } permission && !(await permissions.GetAsync(cancellationToken).ConfigureAwait(false)).Has(permission))
        {
            return PermErrors.FunctionDenied;
        }

        return definition;
    }

    /// <summary>生成当前租户、当前用户视角的导入计划（含可导入的自定义字段，已应用字段权限）。</summary>
    public async Task<Result<ImportPlan>> BuildPlanAsync(string? objectCode, CancellationToken cancellationToken)
    {
        var allowed = await AuthorizeAsync(objectCode, cancellationToken).ConfigureAwait(false);
        if (allowed.IsFailure)
        {
            return allowed.Error;
        }

        var schema = await ObjectFormSchema.BuildAsync(allowed.Value.ObjectCode, FormMode.Create, registry, fieldProvider, fieldAccess, layouts, cancellationToken).ConfigureAwait(false);
        if (schema is null)
        {
            return ImportErrors.ObjectNotImportable;
        }

        return ImportPlanner.Build(allowed.Value, schema, Title(allowed.Value.ObjectCode), texts);
    }

    /// <summary>下载导入模板。</summary>
    public async Task<Result<ImportTemplateFile>> GetTemplateAsync(string objectCode, CancellationToken cancellationToken)
    {
        var planned = await BuildPlanAsync(objectCode, cancellationToken).ConfigureAwait(false);
        if (planned.IsFailure)
        {
            return planned.Error;
        }

        var bytes = await ImportTemplateBuilder.BuildAsync(planned.Value, new ImportMessages(texts), texts, cancellationToken).ConfigureAwait(false);
        var suffix = texts.Text("ui.kernel.import.template.file_suffix");
        return new ImportTemplateFile(Export.ExportFileNames.Safe($"{planned.Value.Title}_{suffix}") + ".xlsx", bytes);
    }

    /// <summary>
    /// 上传文件并提交导入任务：校验准入、模式与文件（扩展名、大小、xlsx 签名），文件存入对象存储，任务参数只带文件引用。
    /// 文件内容（表头、数据）在后台任务里校验，结果与错误回执在任务中心查看。
    /// </summary>
    public async Task<Result<ImportJobDto>> EnqueueAsync(string objectCode, Stream file, long length, string fileName, string? mode, bool dryRun, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(file);
        ArgumentNullException.ThrowIfNull(fileName);

        var planned = await BuildPlanAsync(objectCode, cancellationToken).ConfigureAwait(false);
        if (planned.IsFailure)
        {
            return planned.Error;
        }

        var effectiveMode = string.IsNullOrWhiteSpace(mode) ? ImportModes.Partial : mode.Trim();
        if (!ImportModes.All.Contains(effectiveMode))
        {
            return AppError.Validation(FieldError.Validation("mode", "validation.option_invalid"));
        }

        if (!fileName.EndsWith(".xlsx", StringComparison.OrdinalIgnoreCase))
        {
            return ImportErrors.FileInvalid;
        }

        if (length > Options.ImportMaxFileBytes)
        {
            return new AppError(ImportErrors.FileTooLarge, new Dictionary<string, object?> { ["max"] = Options.ImportMaxFileBytes / (1024 * 1024) });
        }

        // xlsx 是 zip 容器：用文件头快速拒绝明显不是 xlsx 的上传（内容的完整校验在任务里做）
        var signature = new byte[4];
        var read = await file.ReadAtLeastAsync(signature, signature.Length, throwOnEndOfStream: false, cancellationToken).ConfigureAwait(false);
        if (read < signature.Length || signature[0] != 'P' || signature[1] != 'K')
        {
            return ImportErrors.FileInvalid;
        }

        using var content = new MemoryStream();
        await content.WriteAsync(signature, cancellationToken).ConfigureAwait(false);
        await file.CopyToAsync(content, cancellationToken).ConfigureAwait(false);
        if (content.Length > Options.ImportMaxFileBytes)
        {
            return new AppError(ImportErrors.FileTooLarge, new Dictionary<string, object?> { ["max"] = Options.ImportMaxFileBytes / (1024 * 1024) });
        }

        content.Position = 0;
        var sourceKey = SourceKey(tenantContext.TenantId!.Value, Guid.CreateVersion7());
        await storage.PutAsync(sourceKey, content, "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", cancellationToken).ConfigureAwait(false);

        try
        {
            var taskId = await jobs.EnqueueAsync(
                new JobRequest
                {
                    Type = ImportJobHandler.JobType,
                    TitleKey = dryRun ? "ui.kernel.import.job.title_dry" : "ui.kernel.import.job.title",
                    TitleArgs = new Dictionary<string, string>(StringComparer.Ordinal) { ["object"] = planned.Value.Title, ["file"] = fileName },
                    ObjectCode = planned.Value.Definition.ObjectCode,
                    Payload = new ImportJobPayload { ObjectCode = planned.Value.Definition.ObjectCode, Mode = effectiveMode, DryRun = dryRun, SourceKey = sourceKey, FileName = fileName },
                },
                cancellationToken).ConfigureAwait(false);
            return new ImportJobDto { TaskId = taskId };
        }
        catch
        {
            // 任务没有入队：文件没有人会再用到，不留在对象存储里
            await storage.DeleteAsync(sourceKey, CancellationToken.None).ConfigureAwait(false);
            throw;
        }
    }

    /// <summary>业务对象的显示名：资源键 <c>ui.{对象代码}.title</c>，没有时退回对象代码。</summary>
    internal string Title(string objectCode) => texts.Find($"ui.{objectCode}.title") ?? objectCode;

    internal static string Timestamp(DateTimeOffset now, TimeZoneInfo zone) =>
        TimeZoneInfo.ConvertTime(now, zone).ToString("yyyyMMddHHmmss", CultureInfo.InvariantCulture);
}

/// <summary>导入任务的参数（任务中心保存的 JSON）：只带文件引用，不带文件内容。</summary>
internal sealed record ImportJobPayload
{
    public required string ObjectCode { get; init; }

    public required string Mode { get; init; }

    public required bool DryRun { get; init; }

    public required string SourceKey { get; init; }

    public required string FileName { get; init; }
}
