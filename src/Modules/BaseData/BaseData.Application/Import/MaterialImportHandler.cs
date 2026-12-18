using BaseData.Application.Materials;
using BaseData.Contracts.Materials;
using BaseData.Domain.Materials;
using BuildingBlocks.Errors;
using Platform.Kernel.Importing;
using Platform.Kernel.Metadata;
using Platform.Kernel.Numbering;
using Platform.Kernel.Schemas;
using FieldError = BuildingBlocks.Errors.FieldError;

namespace BaseData.Application.Import;

/// <summary>
/// 物料导入（BE-304，F-K09）：引用列（物料分类、计量单位）文件里是编码或名称，解析成 ID 后复用 <see cref="Platform.Kernel.Records.RecordService{TEntity}.CreateAsync"/>，
/// 编码规则、字段权限、校验与操作日志同页面新建；整批导入用同一个事务。
/// </summary>
public sealed class MaterialImportHandler(
    MaterialService materials,
    IMaterialRepository repository,
    IImportLookup lookup,
    INumberingService numbering,
    IObjectFieldProvider fieldProvider) : IImportHandler
{
    private readonly ImportReferenceResolver _resolver = new(lookup, fieldProvider);
    private NumberingMode? _numberingMode;

    public string ObjectCode => MaterialObject.Code;

    public async Task<Result> ValidateAsync(ImportRecord record, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(record);
        var request = await BuildAsync(record, cancellationToken).ConfigureAwait(false);
        if (request.IsFailure)
        {
            return request.Error;
        }

        // 手工编码时重复可在试导入中提前发现；自动编码时文件里的编码不起作用
        if (await IsManualAsync(cancellationToken).ConfigureAwait(false)
            && request.Value.Values.TryGetValue(MaterialFields.Code, out var code)
            && code.GetString() is { Length: > 0 } text
            && await lookup.MaterialCodeExistsAsync(text.Trim(), cancellationToken).ConfigureAwait(false))
        {
            return new AppError(CommonErrors.CodeDuplicated, new Dictionary<string, object?>(StringComparer.Ordinal) { ["code"] = text.Trim() });
        }

        return Result.Ok();
    }

    public async Task<Result> SaveAsync(ImportRecord record, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(record);
        var request = await BuildAsync(record, cancellationToken).ConfigureAwait(false);
        if (request.IsFailure)
        {
            return request.Error;
        }

        var created = await materials.CreateAsync(request.Value, cancellationToken).ConfigureAwait(false);
        return created.IsSuccess ? Result.Ok() : created.Error;
    }

    public Task<Result> SaveAllAsync(IReadOnlyList<ImportRecord> records, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(records);
        return repository.ExecuteInTransactionAsync(
            async token =>
            {
                foreach (var record in records)
                {
                    var saved = await SaveAsync(record, token).ConfigureAwait(false);
                    if (saved.IsFailure)
                    {
                        return saved;
                    }
                }

                return Result.Ok();
            },
            result => result.IsSuccess,
            cancellationToken);
    }

    private async Task<bool> IsManualAsync(CancellationToken cancellationToken)
    {
        if (_numberingMode is null)
        {
            var mode = await numbering.GetModeAsync(MaterialObject.Code, cancellationToken).ConfigureAwait(false);
            _numberingMode = mode.IsSuccess ? mode.Value : NumberingMode.Manual;
        }

        return _numberingMode == NumberingMode.Manual;
    }

    private async Task<Result<SaveRecordRequest>> BuildAsync(ImportRecord record, CancellationToken cancellationToken)
    {
        var values = new Dictionary<string, System.Text.Json.JsonElement>(record.Values, StringComparer.Ordinal);
        var errors = new List<FieldError>();

        if (record.References.TryGetValue(MaterialFields.CategoryId, out var categoryText))
        {
            var category = await _resolver.ResolveCategoryAsync(MaterialFields.CategoryId, categoryText, cancellationToken).ConfigureAwait(false);
            if (category.IsSuccess)
            {
                values = ImportReferenceResolver.WithReference(values, MaterialFields.CategoryId, category.Value);
            }
            else
            {
                errors.AddRange(category.Error.FieldErrors);
            }
        }

        if (record.References.TryGetValue(MaterialFields.UomId, out var unitText))
        {
            var unit = await _resolver.ResolveUnitAsync(MaterialFields.UomId, unitText, cancellationToken).ConfigureAwait(false);
            if (unit.IsSuccess)
            {
                values = ImportReferenceResolver.WithReference(values, MaterialFields.UomId, unit.Value);
            }
            else
            {
                errors.AddRange(unit.Error.FieldErrors);
            }
        }

        var withExt = await _resolver.ApplyExtReferencesAsync(MaterialObject.Code, values, record.References, string.Empty, cancellationToken).ConfigureAwait(false);
        if (withExt.IsFailure)
        {
            errors.AddRange(withExt.Error.FieldErrors);
        }

        if (errors.Count > 0)
        {
            return AppError.Validation(errors);
        }

        return new SaveRecordRequest { Values = withExt.Value };
    }
}
