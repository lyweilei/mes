namespace Platform.Kernel.Approval.UnitTests;

public sealed class ApprovalWireTests
{
    [Fact]
    public void FromDtos_ValidNodes_AreConverted()
    {
        var roleId = Guid.CreateVersion7();
        var userId = Guid.CreateVersion7();

        var (nodes, errors) = ApprovalWire.FromDtos(
        [
            new ApprovalNodeDto { Kind = "user", UserIds = [userId, userId] },
            new ApprovalNodeDto { Kind = "role", RoleId = roleId, SignMode = "any" },
            new ApprovalNodeDto { Kind = "superior", Level = 2 },
            new ApprovalNodeDto { Kind = "department_leader" },
        ]);

        errors.ShouldBeEmpty();
        nodes[0].UserIds.ShouldBe([userId]);
        nodes[0].SignMode.ShouldBe(ApprovalSignMode.All);
        nodes[1].SignMode.ShouldBe(ApprovalSignMode.Any);
        nodes[2].Level.ShouldBe(2);
        nodes[3].DepartmentId.ShouldBeNull();
    }

    [Fact]
    public void FromDtos_InvalidNodes_ReportFieldPaths()
    {
        var (_, errors) = ApprovalWire.FromDtos(
        [
            new ApprovalNodeDto { Kind = "user" },
            new ApprovalNodeDto { Kind = "role" },
            new ApprovalNodeDto { Kind = "superior", Level = 11 },
            new ApprovalNodeDto { Kind = "nope" },
            new ApprovalNodeDto { Kind = "user", UserIds = [Guid.CreateVersion7()], SignMode = "x" },
        ]);

        errors.Select(error => error.Field).ShouldBe(["nodes[0].userIds", "nodes[1].roleId", "nodes[2].level", "nodes[3].kind", "nodes[4].signMode"]);
    }

    [Fact]
    public void SerializeThenDeserialize_RoundTrips()
    {
        var userId = Guid.CreateVersion7();
        var original = new List<ApprovalNode>
        {
            new() { Kind = ApprovalNodeKind.User, SignMode = ApprovalSignMode.Any, UserIds = [userId] },
            new() { Kind = ApprovalNodeKind.Superior, Level = 3 },
        };

        var restored = ApprovalWire.Deserialize(ApprovalWire.Serialize(original));

        restored.Count.ShouldBe(2);
        restored[0].Kind.ShouldBe(ApprovalNodeKind.User);
        restored[0].SignMode.ShouldBe(ApprovalSignMode.Any);
        restored[0].UserIds.ShouldBe([userId]);
        restored[1].Level.ShouldBe(3);
    }

    [Fact]
    public void FromDtos_TooManyNodes_IsRejected()
    {
        var many = Enumerable.Range(0, ApprovalWire.MaxNodes + 1).Select(_ => new ApprovalNodeDto { Kind = "superior" }).ToList();

        ApprovalWire.FromDtos(many).Errors.ShouldHaveSingleItem().Field.ShouldBe("nodes");
    }
}
