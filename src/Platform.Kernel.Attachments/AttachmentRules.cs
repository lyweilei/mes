using System.Text;
using BuildingBlocks.Errors;
using Platform.Kernel.Attachments;
using FieldError = BuildingBlocks.Errors.FieldError;

namespace Platform.Kernel.Attachments;

/// <summary>附件申请的校验与规整（纯函数）。</summary>
internal static class AttachmentRules
{
    public const long BytesPerMb = 1024 * 1024;

    /// <summary>可直接在浏览器里预览的图片类型；其余一律以附件方式下载，避免上传的 HTML / SVG 在站内域下执行。</summary>
    private static readonly Dictionary<string, string> _imageTypes = new(StringComparer.Ordinal)
    {
        [".jpg"] = "image/jpeg",
        [".jpeg"] = "image/jpeg",
        [".png"] = "image/png",
        [".gif"] = "image/gif",
        [".webp"] = "image/webp",
        [".bmp"] = "image/bmp",
    };

    private static readonly Dictionary<string, string> _otherTypes = new(StringComparer.Ordinal)
    {
        [".pdf"] = "application/pdf",
        [".txt"] = "text/plain",
        [".csv"] = "text/csv",
        [".zip"] = "application/zip",
        [".doc"] = "application/msword",
        [".docx"] = "application/vnd.openxmlformats-officedocument.wordprocessingml.document",
        [".xls"] = "application/vnd.ms-excel",
        [".xlsx"] = "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet",
        [".ppt"] = "application/vnd.ms-powerpoint",
        [".pptx"] = "application/vnd.openxmlformats-officedocument.presentationml.presentation",
    };

    public static bool IsImage(string extension) => _imageTypes.ContainsKey(extension);

    /// <summary>去掉路径与控制字符、首尾空白；结果为空返回 <see langword="null"/>。</summary>
    public static string? SanitizeFileName(string? fileName)
    {
        if (string.IsNullOrWhiteSpace(fileName))
        {
            return null;
        }

        var name = fileName.Replace('\\', '/');
        name = name[(name.LastIndexOf('/') + 1)..];
        var builder = new StringBuilder();
        foreach (var rune in name.EnumerateRunes())
        {
            if (!System.Text.Rune.IsControl(rune))
            {
                builder.Append(rune.ToString());
            }
        }

        var cleaned = builder.ToString().Trim();
        return cleaned.Length == 0 ? null : cleaned;
    }

    /// <summary>小写、带点的扩展名；没有扩展名返回空串。</summary>
    public static string ExtensionOf(string fileName)
    {
        var dot = fileName.LastIndexOf('.');
        return dot <= 0 || dot == fileName.Length - 1 ? "" : fileName[dot..].ToLowerInvariant();
    }

    /// <summary>规整 MIME：客户端没给 / 不合法时按扩展名推断，推断不出为 <c>application/octet-stream</c>。图片类型以扩展名为准。</summary>
    public static string ResolveContentType(string extension, string? declared)
    {
        if (_imageTypes.TryGetValue(extension, out var image))
        {
            return image;
        }

        if (_otherTypes.TryGetValue(extension, out var known))
        {
            return known;
        }

        return !string.IsNullOrWhiteSpace(declared) && declared.Length <= 100 && declared.All(character => character is > ' ' and < '\u007f' and not ';')
            ? declared.ToLowerInvariant()
            : "application/octet-stream";
    }

    /// <summary>校验申请；通过返回 <see langword="null"/>。</summary>
    public static AppError? Validate(AttachmentObjectDefinition definition, string? fileName, string extension, long? size)
    {
        var errors = new List<FieldError>();
        if (fileName is null)
        {
            errors.Add(FieldError.Validation("fileName", "validation.required"));
        }
        else if (fileName.EnumerateRunes().Count() > Domain.Attachment.FileNameMaxLength)
        {
            errors.Add(FieldError.Validation("fileName", "validation.max_length", new Dictionary<string, object?>(StringComparer.Ordinal) { ["max"] = Domain.Attachment.FileNameMaxLength }));
        }

        if (size is null)
        {
            errors.Add(FieldError.Validation("size", "validation.required"));
        }
        else if (size <= 0)
        {
            errors.Add(FieldError.Validation("size", "validation.min", new Dictionary<string, object?>(StringComparer.Ordinal) { ["min"] = 1 }));
        }

        if (errors.Count > 0)
        {
            return AppError.Validation(errors);
        }

        if (!definition.EffectiveAccept.Contains(extension, StringComparer.OrdinalIgnoreCase))
        {
            return new AppError(AttachmentErrors.TypeNotAllowed, new Dictionary<string, object?>(StringComparer.Ordinal) { ["ext"] = extension.Length == 0 ? "-" : extension });
        }

        return size > definition.EffectiveMaxSizeMb * BytesPerMb
            ? new AppError(AttachmentErrors.TooLarge, new Dictionary<string, object?>(StringComparer.Ordinal) { ["max"] = definition.EffectiveMaxSizeMb })
            : null;
    }
}
