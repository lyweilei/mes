using System.Text.Json.Nodes;
using Microsoft.AspNetCore.OpenApi;
using Microsoft.OpenApi;

namespace Platform.Kernel.Web;

/// <summary>
/// OpenAPI 文档约定（FE-003 据此用 NSwag 生成前端客户端）：统一的错误响应结构 <c>ProblemDetails</c>，
/// 每个操作都声明可能返回的错误状态码。
/// </summary>
internal static class OpenApiConventions
{
    public const string DocumentName = "v1";

    public const string ProblemSchemaName = "ProblemDetails";

    public const string FieldErrorSchemaName = "ProblemFieldError";

    public const string ProblemContentType = "application/problem+json";

    private const string DefaultExampleType = ProblemDetailsConventions.DefaultType;

    /// <summary>每个接口都可能返回的错误状态码；接口自己声明了同一状态码时以接口为准。</summary>
    private static readonly (string Status, string Description)[] _commonErrors =
    [
        ("400", "请求参数有误或校验失败（common.request.invalid / common.validation.failed）"),
        ("401", "未登录或令牌失效（auth.session.expired）"),
        ("403", "没有权限（perm.function.denied 等）"),
        ("404", "资源不存在，含属于其他租户的资源（common.resource.not_found）"),
        ("409", "并发冲突或重复提交（common.concurrency.conflict / common.request.duplicated）"),
        ("422", "业务规则不允许（见错误码表）"),
        ("500", "未预期错误（common.server.error）"),
    ];

    public static void Configure(OpenApiOptions options)
    {
        // NSwag（FE-003）对 OpenAPI 3.0 的可空写法（nullable: true）支持完整，3.1 的类型数组 / oneOf null 会生成多余的联合类型
        options.OpenApiVersion = OpenApiSpecVersion.OpenApi3_0;

        options.AddDocumentTransformer((document, _, _) =>
        {
            document.Info = new OpenApiInfo
            {
                Title = "MES API",
                Version = DocumentName,
                Description = "错误响应统一为 ProblemDetails（RFC 9457），前端只按 code 分支（docs/standards/04）。",
            };
            document.Components ??= new OpenApiComponents();
            document.Components.Schemas ??= new Dictionary<string, IOpenApiSchema>(StringComparer.Ordinal);
            document.Components.Schemas[FieldErrorSchemaName] = BuildFieldErrorSchema();
            document.Components.Schemas[ProblemSchemaName] = BuildProblemSchema(document);
            return Task.CompletedTask;
        });

        // 对象只含声明的属性（additionalProperties: false）：否则 NSwag 给每个类型加 [key: string]: any 索引签名，
        // 属性名写错也能编译通过，「类型不符即编译失败」就落空了。字典类型自带 additionalProperties，不受影响
        options.AddSchemaTransformer((schema, _, _) =>
        {
            if (schema.Properties is { Count: > 0 } && schema.AdditionalProperties is null)
            {
                schema.AdditionalPropertiesAllowed = false;
            }

            return Task.CompletedTask;
        });

        options.AddOperationTransformer((operation, context, _) =>
        {
            operation.Responses ??= new OpenApiResponses();
            foreach (var (status, description) in _commonErrors)
            {
                if (operation.Responses.ContainsKey(status))
                {
                    continue;
                }

                operation.Responses[status] = new OpenApiResponse
                {
                    Description = description,
                    Content = new Dictionary<string, OpenApiMediaType>(StringComparer.Ordinal)
                    {
                        [ProblemContentType] = new() { Schema = new OpenApiSchemaReference(ProblemSchemaName, context.Document) },
                    },
                };
            }

            return Task.CompletedTask;
        });
    }

    private static OpenApiSchema Text(string description) => new() { Type = JsonSchemaType.String, Description = description };

    private static OpenApiSchema Args() => new()
    {
        Type = JsonSchemaType.Object,
        Description = "文案占位符参数（docs/standards/05 §3）",
        AdditionalProperties = new OpenApiSchema(),
    };

    private static OpenApiSchema BuildFieldErrorSchema() => new()
    {
        Type = JsonSchemaType.Object,
        Description = "字段级错误（docs/standards/04 §2）",
        Required = new HashSet<string>(StringComparer.Ordinal) { "field", "code", "messageKey" },
        AdditionalPropertiesAllowed = false,
        Properties = new Dictionary<string, IOpenApiSchema>(StringComparer.Ordinal)
        {
            ["field"] = Text("字段路径，如 lines[3].childMaterialId"),
            ["code"] = Text("错误码或校验规则键（validation.*）"),
            ["messageKey"] = Text("资源键"),
            ["args"] = Args(),
        },
    };

    private static OpenApiSchema BuildProblemSchema(OpenApiDocument document)
    {
        return new OpenApiSchema
        {
            Type = JsonSchemaType.Object,
            AdditionalPropertiesAllowed = false,
            Description = "统一错误响应（docs/standards/04 §2）",
            Required = new HashSet<string>(StringComparer.Ordinal) { "status", "code", "messageKey", "traceId" },
            Properties = new Dictionary<string, IOpenApiSchema>(StringComparer.Ordinal)
            {
                ["type"] = Text("固定为 about:blank"),
                ["title"] = Text("后端渲染的中文文案，仅供日志与调试；前端用 messageKey 取文案"),
                ["status"] = new OpenApiSchema { Type = JsonSchemaType.Integer, Format = "int32" },
                ["code"] = Text("错误码，前端分支依据"),
                ["messageKey"] = Text("资源键，固定为 error. + code"),
                ["args"] = Args(),
                ["detail"] = Text("面向开发的细节；生产环境不含堆栈"),
                ["traceId"] = Text("追踪号，用户报障时提供"),
                ["errors"] = new OpenApiSchema { Type = JsonSchemaType.Array, Items = new OpenApiSchemaReference(FieldErrorSchemaName, document), Description = "字段级错误，可为空" },
            },
            Examples =
            [
                new JsonObject
                {
                    ["type"] = DefaultExampleType,
                    ["title"] = "数据不存在或已被删除",
                    ["status"] = 404,
                    ["code"] = "common.resource.not_found",
                    ["messageKey"] = "error.common.resource.not_found",
                    ["traceId"] = "00-4bf92f3577b34da6a3ce929d0e0e4736-00f067aa0ba902b7-01",
                },
            ],
        };
    }
}
