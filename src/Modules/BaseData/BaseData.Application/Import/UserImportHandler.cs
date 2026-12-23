using System.Text.Json;
using BaseData.Application.Users;
using BaseData.Contracts.Users;
using BaseData.Domain.Users;
using BuildingBlocks.Errors;
using Platform.Kernel.Accounts;
using Platform.Kernel.MultiTenancy;
using Platform.Kernel.Errors;
using Platform.Kernel.Importing;
using Platform.Kernel.Metadata;
using Platform.Kernel.Numbering;
using Platform.Kernel.Schemas;
using FieldError = BuildingBlocks.Errors.FieldError;

namespace BaseData.Application.Import;

/// <summary>
/// 用户导入（F-A05 / F-B09，ADR 0087）：所属部门列文件里是部门编码或名称（多个用「、」分隔），解析成 ID 后复用
/// <see cref="Platform.Kernel.Records.RecordService{TEntity}.CreateAsync"/>，名额、手机号全平台唯一、字段权限、校验与操作日志同页面新建。
/// 整批导入用同一个事务；平台层账号登记不在这个事务里，整批失败时按已登记的用户逐个撤销，释放手机号。
/// </summary>
public sealed class UserImportHandler(
    UserService users,
    IUserRepository repository,
    ITenantUserAccountRegistry accounts,
    ITenantContext tenantContext,
    IImportLookup lookup,
    INumberingService numbering,
    IObjectFieldProvider fieldProvider) : IImportHandler
{
    private readonly ImportReferenceResolver _resolver = new(lookup, fieldProvider);
    private NumberingMode? _numberingMode;

    public string ObjectCode => UserObject.Code;

    public async Task<Result> ValidateAsync(ImportRecord record, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(record);
        var request = await BuildAsync(record, cancellationToken).ConfigureAwait(false);
        if (request.IsFailure)
        {
            return request.Error;
        }

        // 手工编码时账号重复可在试导入中提前发现；手机号被占用同理（名额与并发冲突要到落库时才能确定）
        if (await IsManualAsync(cancellationToken).ConfigureAwait(false)
            && Text(request.Value, UserFields.Account) is { Length: > 0 } account
            && await lookup.UserAccountExistsAsync(account, cancellationToken).ConfigureAwait(false))
        {
            return new AppError(CommonErrors.CodeDuplicated, new Dictionary<string, object?>(StringComparer.Ordinal) { ["code"] = account });
        }

        if (Text(request.Value, UserFields.Phone) is { Length: > 0 } phone && await accounts.IsPhoneOccupiedAsync(tenantContext.TenantId!.Value, phone, cancellationToken).ConfigureAwait(false))
        {
            return AppError.Validation(FieldError.FromCode(UserFields.Phone, AuthErrors.PhoneOccupied));
        }

        return Result.Ok();
    }

    public async Task<Result> SaveAsync(ImportRecord record, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(record);
        var created = await CreateAsync(record, cancellationToken).ConfigureAwait(false);
        return created.IsSuccess ? Result.Ok() : created.Error;
    }

    public async Task<Result> SaveAllAsync(IReadOnlyList<ImportRecord> records, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(records);
        var createdIds = new List<Guid>();
        Result result;
        try
        {
            result = await repository.ExecuteInTransactionAsync(
                async token =>
                {
                    foreach (var record in records)
                    {
                        var created = await CreateAsync(record, token).ConfigureAwait(false);
                        if (created.IsFailure)
                        {
                            return created.Error;
                        }

                        createdIds.Add(created.Value);
                    }

                    return Result.Ok();
                },
                saved => saved.IsSuccess,
                cancellationToken).ConfigureAwait(false);
        }
        catch (Exception)
        {
            await UnregisterAsync(createdIds).ConfigureAwait(false);
            throw;
        }

        if (result.IsFailure)
        {
            await UnregisterAsync(createdIds).ConfigureAwait(false);
        }

        return result;
    }

    private async Task<Result<Guid>> CreateAsync(ImportRecord record, CancellationToken cancellationToken)
    {
        var request = await BuildAsync(record, cancellationToken).ConfigureAwait(false);
        if (request.IsFailure)
        {
            return request.Error;
        }

        var created = await users.CreateAsync(request.Value, cancellationToken).ConfigureAwait(false);
        return created.IsSuccess ? created.Value.Id : created.Error;
    }

    /// <summary>整批回滚后，数据库里的用户没了，平台层已登记的账号要撤销（尽力而为）。</summary>
    private async Task UnregisterAsync(List<Guid> userIds)
    {
        foreach (var id in userIds)
        {
            try
            {
                await accounts.UnregisterAsync(id, CancellationToken.None).ConfigureAwait(false);
            }
            catch (Exception)
            {
                // 补偿尽力而为：原失败比补偿失败更值得返回
            }
        }
    }

    private async Task<bool> IsManualAsync(CancellationToken cancellationToken)
    {
        if (_numberingMode is null)
        {
            var mode = await numbering.GetModeAsync(UserObject.Code, cancellationToken).ConfigureAwait(false);
            _numberingMode = mode.IsSuccess ? mode.Value : NumberingMode.Manual;
        }

        return _numberingMode == NumberingMode.Manual;
    }

    private static string? Text(SaveRecordRequest request, string key) =>
        request.Values.TryGetValue(key, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString()?.Trim() : null;

    private async Task<Result<SaveRecordRequest>> BuildAsync(ImportRecord record, CancellationToken cancellationToken)
    {
        var values = new Dictionary<string, JsonElement>(record.Values, StringComparer.Ordinal);
        var errors = new List<FieldError>();

        if (record.References.TryGetValue(UserFields.DepartmentIds, out var departmentText))
        {
            var departments = await _resolver.ResolveDepartmentsAsync(UserFields.DepartmentIds, departmentText, cancellationToken).ConfigureAwait(false);
            if (departments.IsSuccess)
            {
                values[UserFields.DepartmentIds] = JsonSerializer.SerializeToElement(departments.Value.Select(id => id.ToString("D")).ToArray());
            }
            else
            {
                errors.AddRange(departments.Error.FieldErrors);
            }
        }

        var withExt = await _resolver.ApplyExtReferencesAsync(UserObject.Code, values, record.References, string.Empty, cancellationToken).ConfigureAwait(false);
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
