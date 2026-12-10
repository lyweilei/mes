namespace Platform.Kernel;

/// <summary>
/// 标注跨租户的平台级操作（登录链路、租户开通、跨租户统计）。
/// 只有带此标注的类才允许注入 <c>SystemDbContext</c> 或使用 BYPASSRLS 连接（docs/standards/01 §5 T4），由架构测试强制。
/// 新增此标注属于高风险改动，需架构负责人评审（docs/standards/02 §5）。
/// </summary>
[AttributeUsage(AttributeTargets.Class, Inherited = false)]
public sealed class PlatformOperationAttribute : Attribute;
