# CLAUDE.md

This file provides guidance to Claude Code (claude.ai/code) when working with code in this repository.

## 开发前必读

**开始任何开发前，先阅读 `docs/standards/README.md`**，并按其中索引读取与本次改动相关的规范（01 后端、02 分支提交、03 评审清单、04 错误码、05 资源键、06 数据库、07 前端）。规范与方案文档冲突时以 `docs/standards/` 为准；对方案的偏离记录在 `docs/adr/`。

## 仓库现状

后端尚无代码（BE-001 解决方案骨架、BE-002 docker compose、BE-003 后端 CI 落地后补充命令，在此之前不要假设任何后端命令存在）。前端骨架（FE-001）与前端 CI（FE-002）已落地。

### 前端命令（在 `web/` 下执行，Node 22 + pnpm 10）

```bash
pnpm install                      # 安装依赖（CI 用 --frozen-lockfile）
pnpm dev                          # 启动后台端 http://localhost:5173，/api 代理到 localhost:5000
pnpm lint                         # ESLint（模块边界、禁中文字面量、资源键存在性），--max-warnings 0
pnpm format:check                 # Prettier 检查；pnpm format 自动格式化
pnpm typecheck                    # 各包 vue-tsc
pnpm test                         # 各包 Vitest（packages/shared 带覆盖率门槛 80%）
pnpm build                        # 构建 apps/*
pnpm audit                        # 依赖漏洞，高危阻断
pnpm --filter @mes/admin exec vitest run src/router/index.spec.ts   # 运行单个测试文件
pnpm --filter @mes/admin exec vitest run -t "未知路径进入 404"       # 按用例名运行
```

CI：`.github/workflows/web-ci.yml`，按上面顺序执行 format:check → lint → typecheck → test → build，另有 audit 作业。

前端要点：模块在 `apps/admin/src/modules/<模块>/index.ts` 用 `defineModule` 登记「页面 key → 组件」，由 `app/modules.ts` 自动收集；资源文件在 `packages/shared/locales/zh-CN/<模块>.json`（扁平点分键、按键排序，由单元测试校验）。前端技术决策见 `docs/adr/0002`。

## 文档地图

| 文件 | 用途 |
| --- | --- |
| `docs/多租户_ERP_框架设计与生产管理模块方案.md` | 技术方案（架构、多租户、模块机制、内核能力、实施路径），引用时用章节号 § |
| `docs/PRD_平台与基础资料_V0.1.md` | Phase 0/1 需求，编号 F-A（账号）/ F-K（内核）/ F-O（运营）/ F-B（基础资料）/ NF；第 10 节「已确认」是产品已拍板的决定 |
| `task.md` | 开发任务计划：PRE / BE / FE / QA 编号、里程碑 M0–M4、依赖与验收；完成任务后更新状态勾选 |
| `docs/standards/` | 工程规范（必读） |
| `docs/adr/` | 架构决策记录 |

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
