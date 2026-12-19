namespace BaseData.Contracts.Materials;

/// <summary>物料状态流转（启用 / 停用）请求：带回读到的 <c>version</c>，防止基于过期状态流转。</summary>
public sealed class TransitionMaterialRequest
{
    public long Version { get; init; }
}
