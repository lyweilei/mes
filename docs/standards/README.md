# 工程规范总览

本目录是项目的工程规范，对应 `task.md` 的准备阶段任务 PRE-11 ~ PRE-13。所有成员（含外包、实施二开）必须遵守；规范与方案文档冲突时，以本目录为准，并回头修订方案文档。

| 文档 | 内容 | 对应任务 |
| --- | --- | --- |
| [01-仓库结构与后端编码规范](01-仓库结构与后端编码规范.md) | 仓库目录、.NET 编码规范、分层与模块边界、多租户编码纪律、API 约定 | PRE-11 |
| [02-分支与提交规范](02-分支与提交规范.md) | 分支模型、命名、提交信息、合并与发布、版本号 | PRE-11 |
| [03-代码评审清单](03-代码评审清单.md) | 评审流程、必查项（多租户安全、BYPASSRLS、迁移、API 兼容等） | PRE-11 |
| [04-错误码规范](04-错误码规范.md) | 错误响应格式、错误码命名、HTTP 状态映射、首批错误码表 | PRE-12 |
| [05-多语言资源键规范](05-多语言资源键规范.md) | 资源键命名、文件组织、占位符、自定义字段文案 | PRE-12 |
| [06-数据库命名与设计规范](06-数据库命名与设计规范.md) | schema 划分、表 / 列 / 索引 / 约束命名、通用列、数据类型、RLS、迁移 | PRE-12 |
| [07-前端编码规范](07-前端编码规范.md) | 前端工程结构、目录与命名、组件规范、列表页通用组件（SfListPage 等，§4.1）、API 与错误处理、多语言、样式 | PRE-13 |
| [08-设计规范](08-设计规范.md) | 品牌色与 token、字体、间距、圆角、阴影、基础组件、统一的列表页范式（所有业务模块照此实现）/ 弹窗 / 登录页范式 | — |

## 配套文件

| 文件 | 作用 |
| --- | --- |
| `/.editorconfig` | 编辑器与 .NET 代码风格、命名规则（编译时强制） |
| `/.gitattributes` | 统一换行符；生成代码标记为 generated，评审时折叠 |
| `/.github/pull_request_template.md` | PR 描述模板与自查清单 |
| `/docs/adr/0001-工程规范阶段的技术决策.md` | 制定规范时对方案的细化与偏离，及其理由 |

## 规范的落地方式

规范只有写进工具才算数。下表是每条硬性规则的自动化落点，M0 的 CI 任务（BE-003、FE-002）负责接入：

| 规则 | 落点 |
| --- | --- |
| 格式、缩进、换行 | `.editorconfig`、`dotnet format`、Prettier |
| 编译警告即错误、可空引用 | `Directory.Build.props` |
| 模块边界三条硬规则 | `tests/Architecture.Tests`（NetArchTest） |
| `SystemDbContext` 只能在标注 `[PlatformOperation]` 的类中使用 | `tests/Architecture.Tests` |
| 每个接口都有跨租户测试 | QA-001 测试基类 + CI 检查 |
| 前端模块之间不互相引用 | ESLint `import-x/no-restricted-paths` |
| 颜色、字号等视觉 token 只定义在 `web/packages/shared/styles/theme.css` | 评审；07 §8 |
| 前端禁止硬编码中文 | ESLint `@intlify/vue-i18n/no-raw-text` |
| 提交信息格式 | commitlint（CI 检查 PR 标题，见 02） |
| 依赖漏洞 | `dotnet list package --vulnerable`、`pnpm audit` |

## 修订

规范变更走 PR，标题前缀 `docs(standards):`，需至少一名后端与一名前端负责人批准。
