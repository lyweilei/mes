using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Platform.Kernel.Modularity;
using Platform.Kernel.Schemas;

namespace Platform.Kernel.Metadata;

/// <summary>
/// 业务对象注册表：启动时从 <see cref="AppModuleCatalog"/> 收集各模块声明的业务对象（声明已由目录校验）。
/// 业务对象是代码声明，不是租户数据，不落库（ADR 0009）。
/// </summary>
internal sealed class BusinessObjectRegistry : IBusinessObjectRegistry
{
    private readonly Dictionary<string, BusinessObjectDefinition> _byCode;
    private readonly Dictionary<string, string> _fingerprints;
    private readonly Dictionary<string, ReferenceTargetDefinition> _referenceTargets;

    public BusinessObjectRegistry(AppModuleCatalog catalog)
    {
        ArgumentNullException.ThrowIfNull(catalog);

        All = [.. catalog.Modules.SelectMany(module => module.BusinessObjects).OrderBy(item => item.Code, StringComparer.Ordinal)];
        _byCode = All.ToDictionary(item => item.Code, StringComparer.Ordinal);
        _fingerprints = All.ToDictionary(item => item.Code, Fingerprint, StringComparer.Ordinal);
        _referenceTargets = catalog.Modules.SelectMany(module => module.ReferenceTargets).ToDictionary(item => item.ObjectCode, StringComparer.Ordinal);
    }

    /// <summary>自定义引用字段可指向的对象（BE-110）。</summary>
    public IEnumerable<ReferenceTargetDefinition> ReferenceTargets => _referenceTargets.Values;

    /// <summary>按对象代码取引用目标；未声明返回 <see langword="null"/>。</summary>
    public ReferenceOptions? ReferenceOptionsFor(string? objectCode) =>
        objectCode is not null && _referenceTargets.TryGetValue(objectCode, out var target)
            ? new ReferenceOptions { ObjectCode = target.ObjectCode, LookupUrl = target.LookupUrl }
            : null;

    public IReadOnlyList<BusinessObjectDefinition> All { get; }

    public BusinessObjectDefinition? Find(string objectCode) =>
        objectCode is not null && _byCode.TryGetValue(objectCode, out var definition) ? definition : null;

    /// <summary>预置字段声明的指纹：随发版改变预置字段时，元数据修订号随之改变（契约 §2）。</summary>
    public string FingerprintOf(string objectCode) => _fingerprints[objectCode];

    /// <summary>预置字段 → 字段清单中的一项。</summary>
    public static ObjectField ToObjectField(BusinessObjectDefinition businessObject, SystemFieldDefinition field) => new()
    {
        Key = field.Key,
        Source = FieldSource.System,
        Type = field.Type,
        LabelKey = businessObject.FieldLabelKey(field),
        Options = field.Options,
        Reference = field.Reference,
        Scale = field.Scale,
        Quantity = field.Quantity,
        Rules = field.Rules,
        Required = field.Required,
        NeverEmpty = field.NeverEmpty,
        SystemReadOnly = field.ReadOnly,
        DefaultValue = field.DefaultValue,
        Immutable = field.Immutable,
        Filterable = field.Filterable,
        ListVisible = field.ListVisible,
        Exportable = field.Exportable,
    };

    private static string Fingerprint(BusinessObjectDefinition businessObject)
    {
        var fields = businessObject.SystemFields.Select(field => ToObjectField(businessObject, field)).ToList();
        var json = JsonSerializer.Serialize(fields, SchemaJson.Options);
        return Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(json)))[..8];
    }
}
