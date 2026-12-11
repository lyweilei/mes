// NSwag extensionCode：原样插入生成的 client.ts（见 nswag.json），只放生成器表达不了的类型。

/**
 * 任意 JSON 值：对应后端 System.Text.Json.JsonElement（筛选值、默认值等，OpenAPI 中为空 Schema `{}`）。
 * NSwag 默认把它生成为对象接口，字符串、数字、数组都赋不进去，因此在 nswag.json 中排除后在此定义。
 */
export type JsonElement =
  string | number | boolean | null | JsonElement[] | { [key: string]: JsonElement }
