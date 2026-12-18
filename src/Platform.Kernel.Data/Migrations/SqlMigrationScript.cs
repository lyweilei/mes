using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace Platform.Kernel.Data.Migrations;

/// <summary>一个迁移脚本：文件名（不含扩展名）为编号，内容的 SHA-256 为校验和。</summary>
public sealed partial record SqlMigrationScript
{
    /// <summary>编号：<c>yyyyMMddHHmmss_动词短语</c>，决定执行顺序（按序号比较）。</summary>
    public required string Id { get; init; }

    /// <summary>脚本正文。由执行器包在一个事务内，脚本自身不得写事务控制语句。</summary>
    public required string Sql { get; init; }

    /// <summary>换行规范化后的 SHA-256（十六进制小写），已执行脚本被改动会被检出。</summary>
    public string Checksum => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(Sql.ReplaceLineEndings("\n"))));

    /// <summary>读取目录下全部 <c>*.sql</c>，按编号排序；命名不合规、含事务控制语句时抛 <see cref="InvalidOperationException"/>。</summary>
    public static IReadOnlyList<SqlMigrationScript> LoadFrom(string directory)
    {
        if (!Directory.Exists(directory))
        {
            throw new DirectoryNotFoundException($"迁移脚本目录不存在：{directory}");
        }

        var scripts = Directory.EnumerateFiles(directory, "*.sql")
            .Select(path => Create(Path.GetFileNameWithoutExtension(path), File.ReadAllText(path)))
            .OrderBy(script => script.Id, StringComparer.Ordinal)
            .ToList();
        return scripts;
    }

    /// <summary>校验编号与内容后创建。</summary>
    public static SqlMigrationScript Create(string id, string sql)
    {
        if (!IdPattern().IsMatch(id))
        {
            throw new InvalidOperationException($"迁移脚本命名不合规：{id}（应为 yyyyMMddHHmmss_小写下划线短语）");
        }

        if (TransactionControl().IsMatch(sql))
        {
            throw new InvalidOperationException($"迁移脚本 {id} 含事务控制语句（BEGIN / COMMIT / ROLLBACK）：执行器已把每个脚本包在一个事务内");
        }

        return new SqlMigrationScript { Id = id, Sql = sql };
    }

    [GeneratedRegex(@"^\d{14}_[a-z0-9_]+$")]
    private static partial Regex IdPattern();

    [GeneratedRegex(@"^\s*(BEGIN|COMMIT|ROLLBACK|START\s+TRANSACTION)\s*;", RegexOptions.IgnoreCase | RegexOptions.Multiline)]
    private static partial Regex TransactionControl();
}
