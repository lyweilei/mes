# CLAUDE.md

This file provides guidance to Claude Code (claude.ai/code) when working with code in this repository.

## 开发前必读

**开始任何开发前，先阅读 `docs/standards/README.md`**，并按其中索引读取与本次改动相关的规范（01 后端、02 分支提交、03 评审清单、04 错误码、05 资源键、06 数据库、07 前端）。规范与方案文档冲突时以 `docs/standards/` 为准；对方案的偏离记录在 `docs/adr/`。

## 开发命令与约定

任务进度以 `task.md` 的状态勾选为准，各项技术决策见 `docs/adr/`；本文件只写长期有效的命令、约定与约束，**不记录任务完成情况或「仓库现状」**，完成任务后也不要往这里追加。

### 后端命令（在仓库根目录执行）

需要 .NET SDK 10（`global.json` 锁定）与 Docker。测试运行器为 Microsoft.Testing.Platform（`global.json` 中已启用），因此 `dotnet test` 要用 `--solution` / `--project`，过滤用 `--filter-*` 而不是 `--filter`。

```bash
dotnet build Mes.slnx                                   # 构建（警告即错误，含禁用 API 检查）
dotnet test --solution Mes.slnx                         # 全部测试
dotnet test --project tests/Architecture.Tests          # 只跑架构测试（模块边界）
dotnet test --project tests/TenantIsolation.Tests       # 跨租户回归（QA-001）+ RLS 专项（QA-002），需要 Docker
MES_RUN_PERF=1 dotnet test --project tests/Performance.Tests   # 列表性能基线（QA-003），约 2 分钟，需要 Docker
dotnet test --project tests/Platform.Kernel.UnitTests --filter-method "*FromModules_WithDuplicateCode_Throws"   # 单个测试
dotnet format Mes.slnx --verify-no-changes              # 格式检查（CI 同款）；去掉 --verify-no-changes 即自动修复
dotnet list Mes.slnx package --vulnerable --include-transitive   # 依赖漏洞扫描
./deploy/dev.sh up                                      # 启动本地依赖：PostgreSQL / Redis / RabbitMQ / MinIO / Jaeger（见 deploy/README.md）
./deploy/dev.sh bootstrap                               # 初始化开发库（幂等）：建全部表 + 开发账号 13800138000（--phone 可改），新数据卷 / reset 后执行一次
dotnet run --project src/Platform.Host                  # 宿主 http://localhost:5100，健康检查 /health
dotnet run --project src/Platform.Gateway               # 网关 http://localhost:5000，/api/** 与 /ops-api/** 转发到宿主
```

- **新增业务模块**：在 `src/Modules/<模块>/` 下建齐 5 个项目（`<模块>.Contracts / Domain / Application / Infrastructure / Api`），在 `*.Api` 中实现一个 `IAppModule`（`Code` = 模块目录名小写 = schema 名），再 `dotnet sln Mes.slnx add`。宿主与架构测试通过通配符项目引用自动纳入，无需改宿主；数据库 schema 在 `deploy/postgres/init/` 中追加
- **模块数据访问**：在 `*.Infrastructure` 中派生 `TenantDbContext`（实体实现 `ITenantOwned`），在 `IAppModule.RegisterServices` 中 `services.AddTenantDbContext<T>(Code)`；读写都包在事务里（`ExecuteInTransactionAsync`），事务外的 EF 命令会抛异常。集成测试（`tests/*.IntegrationTests`）用 Testcontainers 起 PostgreSQL，需要 Docker
- **新接口要声明功能权限**：写 `.RequirePermission(<模块>Permissions.X)`（权限项在 `IAppModule.Permissions` 声明，显示名 `perm.<code>` 写进 `web/packages/shared/locales/zh-CN/perm.json`）；`PermissionDeclarationTests` 检查声明与使用对得上。读取带部门归属的数据要经 `IDataScopeProvider` 过滤，范围外按 ID 访问返回 404
- **新接口必须有跨租户回归用例**：在 `tests/TenantIsolation.Tests/Specs/<模块>/` 下继承 `TenantIsolationSpec`，为每个接口声明 `CrossTenantCase`（`NotFound` / `NotListed` / `Custom`），`Method` + 路由模板须与端点逐字一致；不访问租户数据的接口用 `.ExemptFromTenantIsolation("理由")`。未覆盖则 `CoverageTests` 失败。范本见 `Specs/Probe/ProbeItemIsolationSpec.cs`
- **导入**：在 `IAppModule.ImportObjects` 声明 `ImportObjectDefinition`（有明细须给 `KeyField`），并 `services.AddImportHandler<T>()` 实现 `IImportHandler`（`ValidateAsync` / `SaveAsync` / `SaveAllAsync`，整批在同一事务内）；模板、解析、校验、任务、错误回执由内核（`Platform.Kernel.ImportExport/Import`）提供，决策见 `docs/adr/0071`。导入接口自带跨租户用例（`ImportIsolationSpec`）
- **错误处理**：错误码在各自项目的 `*Errors` 静态类中声明为 `ErrorCode`（`BuildingBlocks.Errors`），业务失败返回 `Result` / `Result<T>`，端点用 `.ToHttpResult()` 转成 ProblemDetails。新增错误码要同时：登记到规范 04 §5 表、在 `web/packages/shared/locales/zh-CN/<模块>.json` 加 `error.<code>` 文案，否则架构测试 `ErrorCodeTests` 失败（后端直接嵌入前端资源文件渲染 `title`）
- OpenAPI 文档 `http://localhost:5100/openapi/v1.json`（只在宿主上，网关不转发）；每个响应带 `X-Trace-Id`；日志为 Serilog（配置节 `Serilog`），`Otlp:Endpoint` 有值时追踪导出到 Jaeger（http://localhost:16686）
- **可扩展业务对象（自定义字段）**：在 `IAppModule.BusinessObjects` 中声明 `BusinessObjectDefinition(代码, "<schema>.<表>") { SystemFields = [...] }`（预置字段显示名键 `field.<对象>.<键的蛇形>`），实体实现 `IExtensible`（`BuildingBlocks.Metadata`）即自动得到 `ext jsonb` 列与 GIN 索引 `gx_<表>_ext`；字段清单（预置 + 自定义 + `revision`）只通过 `IObjectFieldProvider` 读取。字段管理接口在 `/api/kernel/business-objects/{objectCode}/fields[/{fieldKey}]`（自定义字段键 `ext.<编码>`）；删除只做标记、编码不复用
- **改了接口就要同步前端客户端**（FE-003）：构建宿主会把 OpenAPI 文档写到 `web/packages/api-client/openapi/openapi.json`，再在 `web/` 下 `pnpm api:generate`（NSwag，需先 `dotnet tool restore`）重新生成 `src/generated/client.ts`，两者一起提交，CI 分别检查。每个接口要 `.WithName("<操作名>")`（即客户端方法名，唯一）并用 `.Produces<T>()` 声明响应类型
- **本地开发库初始化**（`tools/Mes.DevBootstrap`，仅开发用，决策见 `docs/adr/0023`）：按宿主开发环境装配，以 `erp_owner` 执行各 DbContext 的 `GenerateCreateScript()`（按表判断已建则跳过，部分缺失时报错、需 `./deploy/dev.sh reset`），再经 `ITenantUserAccountRegistry` 登记开发账号（固定开发租户 `01930000-0000-7000-8000-000000000001`）；登录验证码打印在宿主日志里。迁移执行器就绪后改为执行迁移
- 测试公共库 `tests/Platform.Testing`（`MesPostgresDatabase`：按 `deploy/postgres/init` 初始化的 Testcontainers PostgreSQL；`MesHostFactory<Program>`：真实宿主 + 测试认证 + 自动建表，模块的 HTTP 集成测试用它，范本见 `tests/BaseData.IntegrationTests`），在测试项目中引用即可
- 包版本只写在 `Directory.Packages.props`；禁用 API 清单在 `BannedSymbols.txt`
- CI：`.github/workflows/backend-ci.yml`（格式、构建、架构测试、测试、漏洞扫描）、`pr-title.yml`（PR 标题符合 Conventional Commits）、`perf-baseline.yml`（列表性能基线，相关路径的 PR 与每周）
- 后端技术决策见 `docs/adr/0003`

### 前端命令（在 `web/` 下执行，Node 22 + pnpm 10）

```bash
pnpm install                      # 安装依赖（CI 用 --frozen-lockfile）
pnpm dev                          # 启动后台端 http://localhost:5173，/api 代理到 localhost:5000
pnpm dev:wechat                   # 启动微信端 http://localhost:5174（开发时放行非微信浏览器）
pnpm dev:ops                      # 启动运营后台 http://localhost:5175，/ops-api 代理到 localhost:5000
pnpm lint                         # ESLint（模块边界、禁中文字面量、资源键存在性），--max-warnings 0
pnpm format:check                 # Prettier 检查；pnpm format 自动格式化
pnpm typecheck                    # 各包 vue-tsc
pnpm test                         # 各包 Vitest（packages/shared 带覆盖率门槛 80%）
pnpm build                        # 构建 apps/*
pnpm audit                        # 依赖漏洞，高危阻断
pnpm api:generate                 # 由 packages/api-client/openapi/openapi.json 重新生成 API 客户端（需 .NET SDK 与 dotnet tool restore）
pnpm --filter @mes/admin exec vitest run src/router/index.spec.ts   # 运行单个测试文件
pnpm --filter @mes/admin exec vitest run -t "未知路径进入 404"       # 按用例名运行
```

CI：`.github/workflows/web-ci.yml`，先检查生成的 API 客户端与 OpenAPI 文档一致，再按上面顺序执行 format:check → lint → typecheck → test → build，另有 audit 作业。

前端要点：模块在 `apps/admin/src/modules/<模块>/index.ts` 用 `defineModule` 登记「页面 key → 组件」，由 `app/modules.ts` 自动收集；开发页用页面 key `<模块>.dev.<页面>` 只在 `import.meta.env.DEV` 时登记，路由自动为 `/dev/<模块>/<页面>`（如 Schema 表单样例页 `/dev/kernel/schema_form`、表格样例页 `/dev/kernel/schema_table`），契约样例可用别名 `@contracts/*` 导入；资源文件在 `packages/shared/locales/zh-CN/<模块>.json`（扁平点分键、按键排序，由单元测试校验）。前端技术决策见 `docs/adr/0002`。

## 文档地图

| 文件                                            | 用途                                                                                                                                                                                   |
| ----------------------------------------------- | -------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------- |
| `docs/多租户_ERP_框架设计与生产管理模块方案.md` | 技术方案（架构、多租户、模块机制、内核能力、实施路径），引用时用章节号 §                                                                                                               |
| `docs/PRD_平台与基础资料_V0.1.md`               | Phase 0/1 需求，编号 F-A（账号）/ F-K（内核）/ F-O（运营）/ F-B（基础资料）/ NF；第 10 节「已确认」是产品已拍板的决定                                                                  |
| `task.md`                                       | 开发任务计划：PRE / BE / FE / QA 编号、里程碑 M0–M4、依赖与验收；完成任务后更新状态勾选                                                                                                |
| `docs/contracts/schema-contract.md`             | 表单 / 列表 Schema 契约（CO-001）：C# 类型在 `Platform.Kernel/Schemas`，TS 类型在 `packages/shared/src/schema`，样例在 `docs/contracts/samples/`（两端测试共用）；修改须前后端共同评审 |
| `docs/standards/`                               | 工程规范（必读）                                                                                                                                                                       |
| `docs/adr/`                                     | 架构决策记录                                                                                                                                                                           |
| `deploy/README.md`                              | 本地开发环境：端口、账号、数据库角色                                                                                                                                                   |
| `docs/qa/`                                      | 测试与验收记录（如 QA-003 性能基线）                                                                                                                                                   |

做需求时以 PRD 为准；分支名、提交信息引用 `task.md` 的任务编号（如 `feature/BE-104-user-limit`、`Refs: BE-104`）。

## 总体架构

面向离散制造业的多租户 SaaS ERP/MES。**模块化单体**：一个 .NET 10 进程承载平台内核与所有业务模块，模块间走进程内事件总线；前面是 YARP 网关；数据在 PostgreSQL 单库多 schema。

- **后端** `src/`：`Platform.Host`（只装配）、`Platform.Gateway`、`Platform.Kernel` + `Platform.Kernel.*`（内核能力）、`Platform.Identity`（登录）、`Platform.TenantManagement`（运营后台）、`BuildingBlocks`、`Modules/<模块>/`。每个业务模块固定 5 个项目：`Contracts / Domain / Application / Infrastructure / Api`，通过实现 `IAppModule` 自行声明权限项、菜单、可扩展业务对象和租户初始化数据。
- **前端** `web/`：pnpm workspace，`apps/admin`（后台，Element Plus + vxe-table）、`apps/wechat`（微信车间端，vant）、`apps/ops`（运营后台），共用 `packages/api-client`（NSwag 生成，勿手改）与 `packages/shared`（错误码、多语言资源、请求封装）。
- **读写分离**：命令走 EF Core 聚合，一个命令一个事务；查询与列表走 Dapper 手写 SQL 直接返回 DTO。
- **内核能力由内核提供，模块不得自建**：自定义字段（`ext jsonb`）、Schema 表单 / 表格、编码规则、单据状态机（状态与流转系统内置固化，租户不可改）、公式（只在服务端求值）、权限（功能 / 按部门的数据权限 / 字段）、审批流、打印、导入导出、操作日志、附件、消息。数量舍入只能调用内核实现。

## 不可违反的约束

**多租户隔离**（共享库 + `tenant_id` 行级隔离，EF 全局过滤器 + PostgreSQL RLS 两层防护，详见规范 01 §5、06 §7）：

- 业务代码不写 `tenant_id` 过滤、不调用 `IgnoreQueryFilters()`；租户只从令牌解析的 `ITenantContext` 获取
- RLS 租户变量只能在事务内设置：`set_config('app.tenant_id', …, true)`，禁止会话级 `SET`（连接池会串租户）
- `SystemDbContext` / BYPASSRLS 连接只能用在标注 `[PlatformOperation]` 的类中（登录链路、租户开通、跨租户统计）
- 缓存 key、Hangfire 作业、集成事件、SignalR 分组都必须带租户，且只通过内核提供的服务发出
- 每个新接口都要接入跨租户回归测试；属于其他租户的资源返回 404

**模块边界**：模块之间只能引用对方的 `*.Contracts`；跨模块写只能发集成事件；跨模块读只能用 Contracts 查询接口；禁止跨模块 JOIN 与跨 schema 外键。这些由 `tests/Architecture.Tests` 强制。

**数据与接口约定**：一个模块一个 schema、表不加前缀、蛇形命名；主键 UUID v7；数量 `numeric(18,6)` 且在 API 中以字符串传输；时间 `timestamptz` / `DateTimeOffset` 并通过 `TimeProvider` 获取；错误用 ProblemDetails 返回 `code` + `messageKey`，前端只按错误码分支；所有用户可见文案走资源键，不硬编码中文。

**前端**：CRUD 页面用 Schema 渲染器而不是手写；只通过生成的 API 客户端调用后端；`modules/*` 之间不互相引用。

## 已确定的关键产品决定（易被误改）

- 登录：全系统只有「手机号 + 短信验证码」，无密码；一个手机号唯一对应一个租户；后台用户与车间工人同一账号体系（即基础资料【用户】）；微信端走平台统一服务号，openid 只能由服务端用 code 换取
- 运营后台使用平台层独立账号（同样验证码登录）；平台人员进入客户租户时使用客户的租户管理员账号
- 收费按「模块 + 用户数」；唯一的限制是启用用户数，满额后禁止新增或启用用户
- 不做多单位换算；不做车间日历；不考虑集团多工厂（一个工厂一个租户）；租户只有开启 / 停用两种状态，到期宽限期满自动停用
- 审批找不到审批人时流程异常挂起，由管理员打回发起人重新审核

## Git

在指定的开发分支上提交；提交信息遵循 Conventional Commits（`<类型>(<范围>): <中文摘要>`，见规范 02）。
