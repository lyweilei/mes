// 后端 API 客户端（FE-003）：src/generated 由 NSwag 根据 openapi/openapi.json 生成，勿手改。
// 重新生成：仓库根目录构建宿主（dotnet build src/Platform.Host）更新文档，再在 web/ 下执行 pnpm api:generate
export * from './generated/client'
export { isProblemDetails } from './problem-details'
export { createLookup } from './lookup'
export type { Lookup, LookupItem, LookupParams, LookupResult } from './lookup'
