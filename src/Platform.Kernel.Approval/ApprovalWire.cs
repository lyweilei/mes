using System.Text.Json;
using System.Text.Json.Serialization;
using BuildingBlocks.Errors;

namespace Platform.Kernel.Approval;

/// <summary>审批节点在接口、存储（jsonb）与领域类型之间的转换与校验。</summary>
internal static class ApprovalWire
{
    public const int MaxNodes = 20;
    public const int MaxLevel = 10;
    public const int MaxUsersPerNode = 50;

    private static readonly JsonSerializerOptions _json = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.SnakeCaseLower) },
    };

    public static string Serialize(IReadOnlyList<ApprovalNode> nodes) => JsonSerializer.Serialize(nodes, _json);

    public static IReadOnlyList<ApprovalNode> Deserialize(string json) => JsonSerializer.Deserialize<List<ApprovalNode>>(json, _json) ?? [];

    public static string KindToWire(ApprovalNodeKind kind) => kind switch
    {
        ApprovalNodeKind.User => "user",
        ApprovalNodeKind.Role => "role",
        ApprovalNodeKind.Superior => "superior",
        ApprovalNodeKind.DepartmentLeader => "department_leader",
        _ => throw new ArgumentOutOfRangeException(nameof(kind)),
    };

    public static string SignModeToWire(ApprovalSignMode mode) => mode == ApprovalSignMode.All ? "all" : "any";

    public static ApprovalNodeDto ToDto(ApprovalNode node) => new()
    {
        Kind = KindToWire(node.Kind),
        SignMode = SignModeToWire(node.SignMode),
        UserIds = node.UserIds,
        RoleId = node.RoleId,
        Level = node.Level,
        DepartmentId = node.DepartmentId,
    };

    /// <summary>校验并转换；节点之间的错误按 <c>nodes[i].field</c> 报告。</summary>
    public static (IReadOnlyList<ApprovalNode> Nodes, IReadOnlyList<FieldError> Errors) FromDtos(IReadOnlyList<ApprovalNodeDto>? dtos)
    {
        var errors = new List<FieldError>();
        var nodes = new List<ApprovalNode>();
        var list = dtos ?? [];

        if (list.Count > MaxNodes)
        {
            errors.Add(FieldError.Validation("nodes", "validation.max", new Dictionary<string, object?>(StringComparer.Ordinal) { ["max"] = MaxNodes }));
            return (nodes, errors);
        }

        for (var i = 0; i < list.Count; i++)
        {
            var dto = list[i];
            var path = $"nodes[{i}]";
            var kind = dto.Kind switch
            {
                "user" => (ApprovalNodeKind?)ApprovalNodeKind.User,
                "role" => ApprovalNodeKind.Role,
                "superior" => ApprovalNodeKind.Superior,
                "department_leader" => ApprovalNodeKind.DepartmentLeader,
                _ => null,
            };
            var sign = dto.SignMode switch
            {
                null or "all" => (ApprovalSignMode?)ApprovalSignMode.All,
                "any" => ApprovalSignMode.Any,
                _ => null,
            };

            if (kind is null)
            {
                errors.Add(FieldError.Validation($"{path}.kind", "validation.option_invalid"));
                continue;
            }

            if (sign is null)
            {
                errors.Add(FieldError.Validation($"{path}.signMode", "validation.option_invalid"));
                continue;
            }

            var users = (dto.UserIds ?? []).Distinct().ToList();
            switch (kind.Value)
            {
                case ApprovalNodeKind.User when users.Count is 0 or > MaxUsersPerNode:
                    errors.Add(FieldError.Validation($"{path}.userIds", users.Count == 0 ? "validation.required" : "validation.max"));
                    break;
                case ApprovalNodeKind.Role when dto.RoleId is null:
                    errors.Add(FieldError.Validation($"{path}.roleId", "validation.required"));
                    break;
                case ApprovalNodeKind.Superior when dto.Level is < 1 or > MaxLevel:
                    errors.Add(FieldError.Validation($"{path}.level", "validation.max"));
                    break;
            }

            nodes.Add(new ApprovalNode
            {
                Kind = kind.Value,
                SignMode = sign.Value,
                UserIds = kind == ApprovalNodeKind.User ? users : [],
                RoleId = kind == ApprovalNodeKind.Role ? dto.RoleId : null,
                Level = kind == ApprovalNodeKind.Superior ? dto.Level ?? 1 : null,
                DepartmentId = kind == ApprovalNodeKind.DepartmentLeader ? dto.DepartmentId : null,
            });
        }

        return (nodes, errors);
    }
}
