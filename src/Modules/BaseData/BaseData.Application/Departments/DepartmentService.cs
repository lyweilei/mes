using System.Text.Json;
using System.Text.Json.Nodes;
using BaseData.Contracts.Departments;
using BaseData.Domain;
using BaseData.Domain.Departments;
using BuildingBlocks.Errors;
using Platform.Kernel.Errors;
using Platform.Kernel.Lists;
using Platform.Kernel.Metadata;
using Platform.Kernel.Permissions;
using Platform.Kernel.Records;

using FieldError = BuildingBlocks.Errors.FieldError;

namespace BaseData.Application.Departments;

/// <summary>
/// 部门用例（F-B07，BE-101）：读写、校验、编码、并发、列表查询等通用流程由内核 <see cref="RecordService{TEntity}"/> 提供，
/// 本类只声明部门自己的差异：字段映射；选择的上级、负责人必须存在，新选的不能是已停用的；上级不能是自己或自己的下级（改上级前先锁树）；
/// 有下级或有用户属于该部门时不可删除（只能停用）。部门的数据范围由 <see cref="DepartmentRowScope"/> 提供，
/// 列表 / 导出 / 读取 / 修改 / 删除都在范围内，范围外按 ID 访问返回 404。
/// </summary>
public sealed class DepartmentService(
    IDepartmentRepository repository,
    IDepartmentUserDirectory users,
    IOrganizationDirectory organization,
    DepartmentRowScope rowScope,
    RecordServiceDependencies dependencies)
    : RecordService<Department>(repository, dependencies)
{
    protected override string ObjectCode => DepartmentObject.Code;

    protected override IReadOnlyList<RecordInputField> InputFields { get; } =
    [
        new(DepartmentFields.Code),
        new(DepartmentFields.Name),
        new(DepartmentFields.ParentId, RecordInputKind.Reference),
        new(DepartmentFields.LeaderUserId, RecordInputKind.Reference),
        new(DepartmentFields.Status),
    ];

    protected override RecordAccessors<Department> Accessors { get; } = new(item => item.Id, item => item.Code, item => item.Version, item => item.Ext);

    protected override bool ChecksReferences => true;

    /// <summary>租户的全部部门（平铺，按编码排序），只含数据范围内的；供用户页、审批流等选择器与组树使用。</summary>
    public async Task<Result<DepartmentListResponse>> ListAsync(CancellationToken cancellationToken)
    {
        if (!Dependencies.TenantContext.IsResolved)
        {
            return AuthErrors.SessionExpired;
        }

        var visible = await rowScope.GetVisibleIdsAsync(cancellationToken).ConfigureAwait(false);
        var departments = await repository.ExecuteInTransactionAsync(repository.ListAsync, cancellationToken).ConfigureAwait(false);
        return new DepartmentListResponse { Items = [.. departments.Where(department => visible is null || visible.Contains(department.Id)).Select(ToDto)] };
    }

    /// <summary>
    /// 当前用户所属的启用部门。只按令牌中的用户取自己的归属，不受部门数据范围影响（这是用户自己的信息，
    /// 不要求部门查看权限）；已停用的部门不返回。
    /// </summary>
    public async Task<Result<MyDepartmentListResponse>> ListMineAsync(CancellationToken cancellationToken)
    {
        if (!Dependencies.TenantContext.IsResolved || Dependencies.TenantContext.UserId is not { } me)
        {
            return AuthErrors.SessionExpired;
        }

        var mine = await organization.GetUserDepartmentIdsAsync(me, cancellationToken).ConfigureAwait(false);
        var departments = await repository.ExecuteInTransactionAsync(repository.ListAsync, cancellationToken).ConfigureAwait(false);
        return new MyDepartmentListResponse
        {
            Items = [.. departments.Where(department => department.IsEnabled && mine.Contains(department.Id))
                .Select(department => new MyDepartmentDto { Id = department.Id, Code = department.Code, Name = department.Name })],
        };
    }

    /// <summary>候选项（引用字段 <c>lookupUrl</c>，契约 §3.4）：只含启用且在数据范围内的部门。</summary>
    public async Task<Result<LookupResponse>> LookupAsync(string? keyword, int? page, int? pageSize, CancellationToken cancellationToken)
    {
        if (!Dependencies.TenantContext.IsResolved)
        {
            return AuthErrors.SessionExpired;
        }

        var visible = await rowScope.GetVisibleIdsAsync(cancellationToken).ConfigureAwait(false);
        var (currentPage, size) = Paging.Normalize(page, pageSize);
        var (items, total) = await repository.ExecuteInTransactionAsync(token => repository.LookupAsync(keyword, visible, currentPage, size, token), cancellationToken).ConfigureAwait(false);
        return new LookupResponse { Items = [.. items.Select(department => new LookupItem { Id = department.Id, Label = department.Name })], Total = total, Page = currentPage, PageSize = size };
    }

    protected override Result<Department> CreateEntity(RecordValues input, string? code, JsonObject ext, DateTimeOffset now, Guid userId) =>
        Department.Create(
            code,
            input.Text(DepartmentFields.Name),
            input.Reference(DepartmentFields.ParentId),
            input.Reference(DepartmentFields.LeaderUserId),
            input.Text(DepartmentFields.Status),
            ext,
            now,
            userId);

    protected override Result UpdateEntity(Department item, RecordValues input, JsonObject ext, DateTimeOffset now, Guid userId) =>
        item.Update(
            input.Has(DepartmentFields.Name) ? input.Text(DepartmentFields.Name) : item.Name,
            ParentIdOf(input, item),
            LeaderIdOf(input, item),
            input.Has(DepartmentFields.Status) ? input.Text(DepartmentFields.Status) : item.Status,
            ext,
            now,
            userId);

    protected override void WriteValues(Department item, RecordValueWriter writer)
    {
        writer.Add(DepartmentFields.Code, item.Code);
        writer.Add(DepartmentFields.Name, item.Name);
        writer.Add(DepartmentFields.ParentId, item.ParentDepartmentId);
        writer.Add(DepartmentFields.LeaderUserId, item.LeaderUserId);
        writer.Add(DepartmentFields.Status, item.Status);
    }

    /// <summary>
    /// 修改上级时先锁树再读，上级不能是自己或自己的下级；上级与负责人必须存在（400 字段错误）；
    /// 改动过的（新增，或与当前值不同的）不能是已停用的（422 <c>common.record.disabled</c>，参数 <c>name</c>）。
    /// </summary>
    protected override async Task<Result> CheckReferencesAsync(RecordValues input, Department? existing, CancellationToken cancellationToken)
    {
        var parentId = existing is null ? input.Reference(DepartmentFields.ParentId) : ParentIdOf(input, existing);
        var leaderId = existing is null ? input.Reference(DepartmentFields.LeaderUserId) : LeaderIdOf(input, existing);

        if (existing is not null && parentId != existing.ParentDepartmentId)
        {
            await repository.LockTreeAsync(cancellationToken).ConfigureAwait(false);
            var parentOf = await repository.GetParentMapAsync(cancellationToken).ConfigureAwait(false);
            if (DepartmentTree.WouldCreateCycle(existing.Id, parentId, parentOf))
            {
                return DepartmentErrors.CircularParent;
            }
        }

        var errors = new List<FieldError>();
        if (parentId is { } parent && parent != existing?.Id)
        {
            if (await repository.FindAsync(parent, cancellationToken).ConfigureAwait(false) is not { } parentDepartment)
            {
                errors.Add(FieldError.Validation(DepartmentFields.ParentId, "validation.reference_invalid"));
            }
            else if (!parentDepartment.IsEnabled && parent != existing?.ParentDepartmentId)
            {
                return new AppError(CommonErrors.RecordDisabled, Name(parentDepartment.Name));
            }
        }

        if (leaderId is { } leader)
        {
            if (await users.FindUserAsync(leader, cancellationToken).ConfigureAwait(false) is not { } user)
            {
                errors.Add(FieldError.Validation(DepartmentFields.LeaderUserId, "validation.reference_invalid"));
            }
            else if (!user.IsEnabled && leader != existing?.LeaderUserId)
            {
                return new AppError(CommonErrors.RecordDisabled, Name(user.Name));
            }
        }

        return errors.Count > 0 ? AppError.Validation(errors) : Result.Ok();
    }

    /// <summary>删除：有下级或有用户属于该部门时不可删除，只能停用（F-B07）。</summary>
    protected override async Task<Result> CheckDeletableAsync(Department item, CancellationToken cancellationToken)
    {
        if (await repository.HasChildrenAsync(item.Id, cancellationToken).ConfigureAwait(false))
        {
            return DepartmentErrors.HasChildren;
        }

        return await users.HasUsersAsync(item.Id, cancellationToken).ConfigureAwait(false) ? CommonErrors.RecordReferenced : Result.Ok();
    }

    protected override async Task AddDisplayAsync(Department item, ObjectFieldSet fields, IDictionary<string, JsonElement> display, CancellationToken cancellationToken)
    {
        if (item.ParentDepartmentId is { } parentId
            && fields.Fields.Any(field => field.Key == DepartmentFields.ParentId)
            && await repository.FindAsync(parentId, cancellationToken).ConfigureAwait(false) is { } parent)
        {
            display[DepartmentFields.ParentId] = JsonSerializer.SerializeToElement(parent.Name);
        }

        if (item.LeaderUserId is { } leaderId
            && fields.Fields.Any(field => field.Key == DepartmentFields.LeaderUserId)
            && await users.FindUserAsync(leaderId, cancellationToken).ConfigureAwait(false) is { } leader)
        {
            display[DepartmentFields.LeaderUserId] = JsonSerializer.SerializeToElement(leader.Name);
        }
    }

    /// <summary>校验之后上级被并发删除（新增 / 修改）；或之后又有人在它下面新增了部门（删除）：外键兜底。</summary>
    protected override AppError? TranslateSaveFailure(Exception exception) => exception switch
    {
        DepartmentRelationViolatedException => AppError.Validation(FieldError.Validation(DepartmentFields.ParentId, "validation.reference_invalid")),
        DepartmentChildrenAppearedException => DepartmentErrors.HasChildren,
        _ => null,
    };

    private static Guid? ParentIdOf(RecordValues input, Department item) =>
        input.Has(DepartmentFields.ParentId) ? input.Reference(DepartmentFields.ParentId) : item.ParentDepartmentId;

    private static Guid? LeaderIdOf(RecordValues input, Department item) =>
        input.Has(DepartmentFields.LeaderUserId) ? input.Reference(DepartmentFields.LeaderUserId) : item.LeaderUserId;

    private static DepartmentDto ToDto(Department department) => new()
    {
        Id = department.Id,
        Code = department.Code,
        Name = department.Name,
        ParentId = department.ParentDepartmentId,
        LeaderUserId = department.LeaderUserId,
        IsEnabled = department.IsEnabled,
        Version = department.Version,
        CreatedAt = department.CreatedAt,
        UpdatedAt = department.UpdatedAt,
    };

    private static Dictionary<string, object?> Name(string name) => new(StringComparer.Ordinal) { ["name"] = name };
}
