using System.Collections.Immutable;
using System.Globalization;
using System.Text.Json;
using Microsoft.Extensions.Options;
using OpenIddict.Abstractions;
using static OpenIddict.Abstractions.OpenIddictConstants;

namespace Platform.Identity.Sessions;

/// <summary>登录发生的位置，记在会话上供用户辨认（PRD F-A05「查看并下线其他设备的会话」）。都可为空。</summary>
/// <param name="DeviceId">请求头 <c>X-Device-Id</c>（前端生成的设备标识）。</param>
/// <param name="IpAddress">连接地址（经网关时为受信转发后的客户端地址）。</param>
/// <param name="UserAgent">浏览器 / 客户端标识。</param>
internal sealed record SessionOrigin(string? DeviceId, string? IpAddress, string? UserAgent);

/// <summary>一个会话（一次登录）。</summary>
/// <param name="Id">会话 ID（OpenIddict 授权 ID）。</param>
/// <param name="CreatedAt">登录时间。</param>
/// <param name="LastActiveAt">最近一次续期或登录的时间。</param>
/// <param name="ExpiresAt">会话到期时间（登录起 7 天，续期不延长）。</param>
/// <param name="DeviceId">设备标识。</param>
/// <param name="IpAddress">登录 / 续期时的地址。</param>
/// <param name="UserAgent">浏览器 / 客户端标识。</param>
/// <param name="IsCurrent">是否正是发出本次请求的会话。</param>
public sealed record SessionInfo(
    Guid Id,
    DateTimeOffset CreatedAt,
    DateTimeOffset LastActiveAt,
    DateTimeOffset ExpiresAt,
    string? DeviceId,
    string? IpAddress,
    string? UserAgent,
    bool IsCurrent);

/// <summary>
/// 会话管理（BE-105，PRD F-A05，ADR 0046）。<b>一个会话 = 一条 OpenIddict 永久授权</b>（ADR 0008 #6）：每次验证码登录建一条，
/// 其刷新令牌与访问令牌都带着授权 ID；吊销授权（并吊销其下令牌）即让该会话<b>立即</b>失效——访问令牌在每次校验时核对授权状态
/// （<c>EnableAuthorizationEntryValidation</c>），刷新令牌不能再续期。
/// </summary>
internal sealed class SessionService(
    IOpenIddictAuthorizationManager authorizations,
    IOpenIddictTokenManager tokens,
    IOptionsMonitor<PlatformIdentityOptions> options,
    TimeProvider timeProvider)
{
    private const string DeviceIdProperty = "device_id";
    private const string IpAddressProperty = "ip_address";
    private const string UserAgentProperty = "user_agent";
    private const string LastActiveProperty = "last_active_at";
    private const int MaxUserAgentLength = 256;

    /// <summary>登录时开一个新会话，返回它的 ID（写进令牌的授权 ID 声明）。</summary>
    public async Task<string> StartAsync(Guid userId, SessionOrigin origin, CancellationToken cancellationToken)
    {
        var now = timeProvider.GetUtcNow();
        var descriptor = new OpenIddictAuthorizationDescriptor
        {
            Subject = userId.ToString(),
            Status = Statuses.Valid,
            Type = AuthorizationTypes.Permanent,
            CreationDate = now,
        };
        descriptor.Scopes.Add(Scopes.OfflineAccess);
        Describe(descriptor.Properties, origin, now);

        var authorization = await authorizations.CreateAsync(descriptor, cancellationToken).ConfigureAwait(false);
        return (await authorizations.GetIdAsync(authorization, cancellationToken).ConfigureAwait(false))!; // 刚创建，必有 ID
    }

    /// <summary>续期时刷新「最近活动」与地址；会话已不存在（被吊销、清理）时忽略。</summary>
    public async Task TouchAsync(string authorizationId, SessionOrigin origin, CancellationToken cancellationToken)
    {
        if (await authorizations.FindByIdAsync(authorizationId, cancellationToken).ConfigureAwait(false) is not { } authorization)
        {
            return;
        }

        var descriptor = new OpenIddictAuthorizationDescriptor();
        await authorizations.PopulateAsync(descriptor, authorization, cancellationToken).ConfigureAwait(false);
        Describe(descriptor.Properties, origin, timeProvider.GetUtcNow());
        await authorizations.UpdateAsync(authorization, descriptor, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>用户当前有效（未吊销、未过期）的全部会话，最近活动在前。</summary>
    public async Task<IReadOnlyList<SessionInfo>> ListAsync(Guid userId, string? currentId, CancellationToken cancellationToken)
    {
        var now = timeProvider.GetUtcNow();
        var sessionLifetime = options.CurrentValue.SessionLifetime;
        var list = new List<SessionInfo>();
        await foreach (var authorization in authorizations.FindBySubjectAsync(userId.ToString(), cancellationToken).ConfigureAwait(false))
        {
            if (await authorizations.GetStatusAsync(authorization, cancellationToken).ConfigureAwait(false) != Statuses.Valid
                || await authorizations.GetTypeAsync(authorization, cancellationToken).ConfigureAwait(false) != AuthorizationTypes.Permanent
                || await authorizations.GetCreationDateAsync(authorization, cancellationToken).ConfigureAwait(false) is not { } createdAt
                || createdAt + sessionLifetime <= now
                || await authorizations.GetIdAsync(authorization, cancellationToken).ConfigureAwait(false) is not { } id
                || !Guid.TryParse(id, out var sessionId))
            {
                continue;
            }

            var properties = await authorizations.GetPropertiesAsync(authorization, cancellationToken).ConfigureAwait(false);
            list.Add(new SessionInfo(
                sessionId,
                createdAt,
                ReadTime(properties, LastActiveProperty) ?? createdAt,
                createdAt + sessionLifetime,
                ReadText(properties, DeviceIdProperty),
                ReadText(properties, IpAddressProperty),
                ReadText(properties, UserAgentProperty),
                string.Equals(id, currentId, StringComparison.OrdinalIgnoreCase)));
        }

        return [.. list.OrderByDescending(session => session.LastActiveAt)];
    }

    /// <summary>下线一个会话。会话不存在、已失效或不属于该用户返回 <see langword="false"/>（调用方按 404 处理，不泄露别人的会话）。</summary>
    public async Task<bool> RevokeAsync(Guid userId, Guid sessionId, CancellationToken cancellationToken)
    {
        var id = sessionId.ToString();
        if (await authorizations.FindByIdAsync(id, cancellationToken).ConfigureAwait(false) is not { } authorization
            || await authorizations.GetSubjectAsync(authorization, cancellationToken).ConfigureAwait(false) != userId.ToString()
            || await authorizations.GetStatusAsync(authorization, cancellationToken).ConfigureAwait(false) != Statuses.Valid)
        {
            return false;
        }

        await RevokeCoreAsync(authorization, id, cancellationToken).ConfigureAwait(false);
        return true;
    }

    /// <summary>下线用户除 <paramref name="exceptId"/> 之外的全部会话，返回下线的个数。</summary>
    public async Task<int> RevokeOthersAsync(Guid userId, string? exceptId, CancellationToken cancellationToken)
    {
        var count = 0;
        await foreach (var authorization in authorizations.FindBySubjectAsync(userId.ToString(), cancellationToken).ConfigureAwait(false))
        {
            var id = await authorizations.GetIdAsync(authorization, cancellationToken).ConfigureAwait(false);
            if (id is null
                || string.Equals(id, exceptId, StringComparison.OrdinalIgnoreCase)
                || await authorizations.GetStatusAsync(authorization, cancellationToken).ConfigureAwait(false) != Statuses.Valid)
            {
                continue;
            }

            await RevokeCoreAsync(authorization, id, cancellationToken).ConfigureAwait(false);
            count++;
        }

        return count;
    }

    /// <summary>用户停用时：全部会话立即失效（PRD F-A05）。</summary>
    public Task<int> RevokeAllAsync(Guid userId, CancellationToken cancellationToken) => RevokeOthersAsync(userId, exceptId: null, cancellationToken);

    private async Task RevokeCoreAsync(object authorization, string id, CancellationToken cancellationToken)
    {
        await authorizations.TryRevokeAsync(authorization, cancellationToken).ConfigureAwait(false);
        await tokens.RevokeByAuthorizationIdAsync(id, cancellationToken).ConfigureAwait(false);
    }

    private static void Describe(Dictionary<string, JsonElement> properties, SessionOrigin origin, DateTimeOffset now)
    {
        Set(properties, DeviceIdProperty, origin.DeviceId);
        Set(properties, IpAddressProperty, origin.IpAddress);
        Set(properties, UserAgentProperty, origin.UserAgent is { Length: > MaxUserAgentLength } agent ? agent[..MaxUserAgentLength] : origin.UserAgent);
        properties[LastActiveProperty] = JsonSerializer.SerializeToElement(now.ToString("O", CultureInfo.InvariantCulture));
    }

    private static void Set(Dictionary<string, JsonElement> properties, string key, string? value)
    {
        if (!string.IsNullOrWhiteSpace(value))
        {
            properties[key] = JsonSerializer.SerializeToElement(value);
        }
    }

    private static string? ReadText(ImmutableDictionary<string, JsonElement> properties, string key) =>
        properties.TryGetValue(key, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;

    private static DateTimeOffset? ReadTime(ImmutableDictionary<string, JsonElement> properties, string key) =>
        ReadText(properties, key) is { } text && DateTimeOffset.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var time) ? time : null;
}
