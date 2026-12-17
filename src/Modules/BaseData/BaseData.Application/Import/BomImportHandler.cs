using System.Text.Json;
using System.Text.Json.Nodes;
using BaseData.Application.Boms;
using BaseData.Contracts.Boms;
using BaseData.Domain.Boms;
using BuildingBlocks.Errors;
using Platform.Kernel.Importing;
using Platform.Kernel.Metadata;
using Platform.Kernel.Numbering;
using Platform.Kernel.Schemas;
using FieldError = BuildingBlocks.Errors.FieldError;

namespace BaseData.Application.Import;

/// <summary>
/// BOM 主从导入（BE-304，F-K09）：表头一个工作表、明细一个工作表，用 BOM 编码关联。父项与子项物料在文件里是物料编码，
/// 解析成 ID 后复用 <see cref="BomService.CreateAsync"/>（版本号、循环引用检测、用量舍入、操作日志同页面新建），导入得到草稿。
/// </summary>
public sealed class BomImportHandler(
    BomService boms,
    IBomRepository repository,
    IImportLookup lookup,
    INumberingService numbering,
    IObjectFieldProvider fieldProvider) : IImportHandler
{
    private readonly ImportReferenceResolver _resolver = new(lookup, fieldProvider);
    private NumberingMode? _numberingMode;

    public string ObjectCode => BomObject.Code;

    public async Task<Result> ValidateAsync(ImportRecord record, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(record);
        var request = await BuildAsync(record, cancellationToken).ConfigureAwait(false);
        if (request.IsFailure)
        {
            return request.Error;
        }

        if (await IsManualAsync(cancellationToken).ConfigureAwait(false)
            && request.Value.Values.TryGetValue(BomFields.Code, out var code)
            && code.ValueKind == JsonValueKind.String
            && code.GetString() is { Length: > 0 } text
            && await lookup.BomCodeExistsAsync(text.Trim(), cancellationToken).ConfigureAwait(false))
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

        var created = await boms.CreateAsync(request.Value, cancellationToken).ConfigureAwait(false);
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
            var mode = await numbering.GetModeAsync(BomObject.Code, cancellationToken).ConfigureAwait(false);
            _numberingMode = mode.IsSuccess ? mode.Value : NumberingMode.Manual;
        }

        return _numberingMode == NumberingMode.Manual;
    }

    private async Task<Result<SaveRecordRequest>> BuildAsync(ImportRecord record, CancellationToken cancellationToken)
    {
        var lines = record.Details.TryGetValue(BomFields.Lines, out var rows) ? rows : [];

        // 一次解析父项与全部子项物料编码
        var codes = lines.Select(line => line.References.GetValueOrDefault(BomLineFields.ChildMaterialId)).OfType<string>().ToList();
        if (record.References.TryGetValue(BomFields.ParentMaterialId, out var parentText))
        {
            codes.Add(parentText);
        }

        var materials = await _resolver.ResolveMaterialsAsync(codes, cancellationToken).ConfigureAwait(false);
        var errors = new List<FieldError>();

        var values = new Dictionary<string, JsonElement>(record.Values, StringComparer.Ordinal);
        if (parentText is not null)
        {
            if (materials.GetValueOrDefault(parentText.Trim()) is { } parentId)
            {
                values = ImportReferenceResolver.WithReference(values, BomFields.ParentMaterialId, parentId);
            }
            else
            {
                errors.Add(FieldError.Validation(BomFields.ParentMaterialId, "validation.reference_invalid"));
            }
        }

        var headerExt = await _resolver.ApplyExtReferencesAsync(BomObject.Code, values, record.References, string.Empty, cancellationToken).ConfigureAwait(false);
        if (headerExt.IsSuccess)
        {
            values = headerExt.Value;
        }
        else
        {
            errors.AddRange(headerExt.Error.FieldErrors);
        }

        var array = new JsonArray();
        foreach (var line in lines)
        {
            var row = new JsonObject();
            var lineValues = await _resolver.ApplyExtReferencesAsync(BomLineObject.Code, line.Values, line.References, $"{BomFields.Lines}.", cancellationToken).ConfigureAwait(false);
            if (lineValues.IsFailure)
            {
                errors.AddRange(lineValues.Error.FieldErrors);
                continue;
            }

            foreach (var (key, value) in lineValues.Value)
            {
                row[key] = JsonNode.Parse(value.GetRawText());
            }

            if (line.References.TryGetValue(BomLineFields.ChildMaterialId, out var childText))
            {
                if (materials.GetValueOrDefault(childText.Trim()) is { } childId)
                {
                    row[BomLineFields.ChildMaterialId] = childId.ToString();
                }
                else
                {
                    errors.Add(FieldError.Validation($"{BomFields.Lines}.{BomLineFields.ChildMaterialId}", "validation.reference_invalid"));
                }
            }

            array.Add(row);
        }

        if (errors.Count > 0)
        {
            return AppError.Validation(errors);
        }

        values[BomFields.Lines] = JsonSerializer.SerializeToElement(array);
        return new SaveRecordRequest { Values = values };
    }
}
