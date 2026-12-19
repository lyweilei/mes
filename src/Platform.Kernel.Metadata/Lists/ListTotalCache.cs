using System.Collections.Concurrent;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace Platform.Kernel.Metadata.Lists;

/// <summary>
/// 大列表总数的短时缓存（ADR 0093）：只缓存「命中行数不少于 <see cref="MinCachedTotal"/>」的总数，存活 <see cref="Ttl"/>。
/// 小结果集的 <c>count(*)</c> 很便宜，且用户刚保存完就要看到准确总数，所以不缓存；大结果集的总数在几秒内差几行，不影响分页。
/// </summary>
/// <remarks>
/// 键由「租户 ID + 表 + 计数语句 + 计数语句实际引用的参数值」组成：租户不同、筛选条件不同、数据范围（可见 ID 集合）不同都不会共用。
/// 进程内缓存（模块化单体单进程），不跨进程共享，也不持久化；条目数有上限，超限先清过期项，仍超限则整体清空。
/// </remarks>
internal sealed partial class ListTotalCache(TimeProvider timeProvider)
{
    /// <summary>低于此行数的总数不缓存。</summary>
    public const long MinCachedTotal = 10_000;

    /// <summary>缓存存活时间：总数最多落后这么久。</summary>
    public static readonly TimeSpan Ttl = TimeSpan.FromSeconds(10);

    internal const int MaxEntries = 4096;

    private readonly ConcurrentDictionary<string, (long Total, DateTimeOffset ExpiresAt)> _entries = new(StringComparer.Ordinal);

    public int Count => _entries.Count;

    /// <summary>生成缓存键。<paramref name="tenantId"/> 必须是令牌解析出的当前租户。</summary>
    public static string KeyFor(Guid tenantId, string tableName, ListQuerySql sql)
    {
        ArgumentNullException.ThrowIfNull(sql);
        var text = new StringBuilder(sql.CountSql);
        // 只取计数语句实际引用的参数（取页语句才用的 LIMIT / OFFSET 不参与，否则翻页就不命中）
        foreach (var name in ParameterRegex().Matches(sql.CountSql).Select(match => match.Groups[1].Value).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal))
        {
            text.Append('\u0001').Append(name).Append('=');
            if (sql.Parameters.TryGetValue(name, out var parameter))
            {
                text.Append(parameter.Type).Append(':').Append(Render(parameter.Value));
            }
        }

        var hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text.ToString())));
        return string.Create(CultureInfo.InvariantCulture, $"{tenantId:N}|{tableName}|{hash}");
    }

    public bool TryGet(string key, out long total)
    {
        if (_entries.TryGetValue(key, out var entry))
        {
            if (entry.ExpiresAt > timeProvider.GetUtcNow())
            {
                total = entry.Total;
                return true;
            }

            _entries.TryRemove(new KeyValuePair<string, (long, DateTimeOffset)>(key, entry));
        }

        total = 0;
        return false;
    }

    /// <summary>记录一次精确计数的结果；小于 <see cref="MinCachedTotal"/> 的不缓存。</summary>
    public void Set(string key, long total)
    {
        if (total < MinCachedTotal)
        {
            return;
        }

        if (_entries.Count >= MaxEntries)
        {
            var now = timeProvider.GetUtcNow();
            foreach (var pair in _entries.Where(pair => pair.Value.ExpiresAt <= now))
            {
                _entries.TryRemove(pair);
            }

            if (_entries.Count >= MaxEntries)
            {
                _entries.Clear();
            }
        }

        _entries[key] = (total, timeProvider.GetUtcNow() + Ttl);
    }

    /// <summary>
    /// 参数值的无歧义序列化：数组每个元素带长度前缀（<c>["a,b"]</c> 与 <c>["a","b"]</c> 不同），时间用往返格式保留小数秒。
    /// </summary>
    private static string Render(object value) => value switch
    {
        string text => Prefixed(text),
        Array array => "[" + string.Concat(array.Cast<object?>().Select(item => Prefixed(RenderScalar(item)))) + "]",
        _ => Prefixed(RenderScalar(value)),
    };

    private static string RenderScalar(object? value) => value switch
    {
        null => string.Empty,
        string text => text,
        DateTimeOffset moment => moment.ToString("O", CultureInfo.InvariantCulture),
        DateTime moment => moment.ToString("O", CultureInfo.InvariantCulture),
        IFormattable formattable => formattable.ToString(null, CultureInfo.InvariantCulture),
        _ => Convert.ToString(value, CultureInfo.InvariantCulture) ?? string.Empty,
    };

    private static string Prefixed(string text) => text.Length.ToString(CultureInfo.InvariantCulture) + ":" + text;

    [GeneratedRegex(@"@(p[0-9]+)\b", RegexOptions.CultureInvariant)]
    private static partial Regex ParameterRegex();
}
