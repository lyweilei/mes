namespace TenantIsolation.Tests.Framework;

/// <summary>
/// 跨租户回归测试基类（QA-001，方案 §12.2）。每个业务对象一个子类，放在 <c>Specs/&lt;模块&gt;/</c> 下，
/// 为它的每个接口声明一个 <see cref="CrossTenantCase"/>；<see cref="CrossTenantRegressionTests"/> 自动执行全部用例。
/// </summary>
/// <remarks>
/// 子类必须是公开的、具有无参构造函数的非抽象类。宿主中没有被任何用例覆盖、也没有标注
/// <c>ExemptFromTenantIsolation</c> 的接口，会让 <see cref="CoverageTests"/> 失败（docs/standards/01 §5 T10）。
/// </remarks>
public abstract class TenantIsolationSpec
{
    /// <summary>本业务对象全部接口的用例。</summary>
    public abstract IEnumerable<CrossTenantCase> Cases { get; }
}
