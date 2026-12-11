namespace Platform.Kernel.Modularity;

/// <summary>可被自定义引用字段指向的业务对象（BE-110，契约 §3.4 <c>ReferenceOptions</c>）。</summary>
/// <param name="ObjectCode">被引用的业务对象代码，如 <c>basedata.unit</c>。</param>
/// <param name="LookupUrl">候选项查询接口（<c>GET</c>，返回 <c>LookupResponse</c>）。</param>
public sealed record ReferenceTargetDefinition(string ObjectCode, string LookupUrl);
