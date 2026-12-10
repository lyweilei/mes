using System.Text;

namespace Platform.Kernel.Data;

/// <summary>
/// PascalCase / camelCase → snake_case（与 EFCore.NamingConventions 的列名规则一致）：<c>MaterialCategory</c> → <c>material_category</c>，
/// <c>BomLine2</c> → <c>bom_line2</c>，<c>unitName</c> → <c>unit_name</c>。动态列表（BE-010）据此把预置字段键映射为列名。
/// </summary>
public static class SnakeCase
{
    /// <summary>转换为蛇形。</summary>
    public static string Convert(string name)
    {
        ArgumentException.ThrowIfNullOrEmpty(name);

        var builder = new StringBuilder(name.Length + 8);
        for (var index = 0; index < name.Length; index++)
        {
            var current = name[index];
            if (char.IsUpper(current))
            {
                var previous = index > 0 ? name[index - 1] : '\0';
                var next = index + 1 < name.Length ? name[index + 1] : '\0';
                var startsWord = index > 0
                    && (char.IsLower(previous) || char.IsDigit(previous) || (char.IsUpper(previous) && char.IsLower(next)));
                if (startsWord)
                {
                    builder.Append('_');
                }

                builder.Append(char.ToLowerInvariant(current));
            }
            else
            {
                builder.Append(current);
            }
        }

        return builder.ToString();
    }
}
