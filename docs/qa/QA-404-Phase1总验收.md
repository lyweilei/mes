# QA-404 Phase 1 总验收

- 任务：task.md QA-404；验收标准：PRD 第 8 节能力覆盖矩阵逐项指到真实用例；空壳模块 ≤ 2 人日；内核能力无模块自建实现
- 日期：2026-12-19
- 结论：**有保留通过**。矩阵 16 项全部有真实用例且本次全量回归通过；「内核能力无模块自建实现」核查通过；**「空壳模块 ≤ 2 人日」没有计时证据，只能给出工作量证据**（第 3 节），不宣称已证明
- 环境：云端容器，.NET 10.0.100，Testcontainers `postgres:16-alpine`（Docker Hub 限流，改从 `mirror.gcr.io` 拉取后打同名标签），Node 22 / pnpm 10

## 1. 能力覆盖矩阵（PRD 第 8 节，逐项）

本次没有新写用例：前序里程碑验收（QA-103 / 204 / 302 / 402）已为各行写了集成验收用例。本次逐项核对用例类在仓库中真实存在，并在第 2 节全量回归里实际运行通过。

| # | 内核能力 | PRD 用例 | 结论 | 真实用例（详细证据见各验收记录） |
| --- | --- | --- | --- | --- |
| 1 | 自定义字段（含筛选） | 物料加「客户料号」并参与列表筛选 | 通过 | `M1AcceptanceTests`、`MaterialQueryTests`（QA-103） |
| 2 | 动态表单（含子表） | 物料、BOM（表头 + 明细）由表单配置渲染 | 通过 | `M1AcceptanceTests`、`FormSchemaApiTests`；子表 `M2AcceptanceTests`（`FormSchemaSubTables_*`）（QA-103、204） |
| 3 | 列表与视图 | 个人视图 / 公共视图 | 通过 | `M1AcceptanceTests`、`ListViewApiTests` |
| 4 | 编码规则 | 物料按分类流水；BOM、工艺路线编码 | 通过 | `M1AcceptanceTests`、`MaterialCodeConcurrencyTests`、`M2AcceptanceTests` |
| 5 | 单据状态机 | 物料启用 / 停用；BOM、工艺路线版本 | 通过 | `MaterialLifecycleTests`、`M2AcceptanceTests`（QA-204，含补做项） |
| 6 | 公式 | 工艺路线工序标准工时 | 通过 | `M2AcceptanceTests`（`Formula_StandardHours_*`）、`Platform.Kernel.Formula.UnitTests` |
| 7 | 功能权限 | BOM 生效按钮仅工艺主管可见 | 通过 | `M2AcceptanceTests`（`StateMachine_*`）、`PermissionApiTests`（QA-101） |
| 8 | 数据权限 | 「所属部门」用户只看本部门用户 | 通过 | `M1AcceptanceTests`、`PermissionApiTests` |
| 9 | 字段权限 | 角色对物料「默认工艺路线」只读 | 通过 | `MaterialLifecycleTests.DefaultRouting_FieldPermission_*` |
| 10 | 打印 | 物料二维码标签、工艺路线卡 | 通过 | `M3AcceptanceTests`、`PresetPrintTemplateTests`（QA-302） |
| 11 | 导入导出 | 物料、BOM（主从）导入与错误回执 | 通过 | `M3AcceptanceTests`、`ImportApiTests`、`ImportScaleTests`、`ListExportEndpointTests` |
| 12 | 操作日志 | 物料字段变更前后值；权限变更日志 | 通过 | `M1AcceptanceTests`、`AuditLogApiTests` |
| 13 | 附件 | 物料图纸、设备说明书 | 通过 | `M3AcceptanceTests`、`AttachmentApiTests`、`CustomAttachmentFieldTests` |
| 14 | 消息通知 | BOM 提交审核通知审批人 | 通过 | `M2AcceptanceTests`（`Approval_*`）、`NotificationTests` |
| 15 | 审批流 | BOM、工艺路线生效审批（含「上级」「部门负责人」） | 通过 | `M2AcceptanceTests`、`ApprovalScenarioTests` |
| 16 | 配置包 | 导出一个租户配置，导入新租户后表现一致 | 通过 | `ConfigPackageAcceptanceTests`、`ConfigPackageNotificationTests`（QA-402） |

另核对 NF-05（每个接口有跨租户测试）：`TenantIsolation.Tests` 全部通过，`CoverageTests` 覆盖检查通过（QA-401）。

## 2. 全量回归（本次实跑）

| 项 | 结果 |
| --- | --- |
| `dotnet build Mes.slnx -c Release` | 0 警告 0 错误 |
| `dotnet format whitespace`（CI 使用的检查） | 通过 |
| `dotnet test --solution Mes.slnx -c Release` | 2268 项：通过 2246、失败 0、跳过 22（默认关闭的性能用例，需 `MES_RUN_PERF=1`，QA-301 / 403 已单独实跑） |
| `dotnet list Mes.slnx package --vulnerable --include-transitive` | 无漏洞 |
| 前端 `pnpm format:check` / `lint` / `typecheck` / `build` | 通过 |
| 前端 `pnpm test` | admin 549、shared 345、ops 75、api-client 21、wechat 8，全部通过 |

## 3. 空壳模块 ≤ 2 人日

- **计时证据缺失**：BE-408 / FE-406 由 AI 助手在会话内完成，当时没有严格计时（ADR 0082 §4 已如实记录），提交历史又经合并压缩，无法事后还原工期。**本次不据此宣称「≤ 2 人日」已被证明**
- **工作量证据**（`sample` 模块，ADR 0084 抽出 `RecordService<TEntity>` 之后的现状）：

| 部分 | 行数 |
| --- | --- |
| Domain（实体、状态常量、错误码） | 190 |
| Application（用例服务） | 123 |
| Infrastructure（DbContext、仓储） | 96 |
| Api（`IAppModule`、端点） | 234 |
| Contracts | 18 |
| 前端（页面映射 + 配置，无手写 CRUD） | 12 + 41 |
| 测试（单测、HTTP 集成、跨租户） | 411 |

  生产代码约 660 行，宿主装配、建表、架构测试、跨租户覆盖检查、权限矩阵测试全部自动纳入，改动既有文件仅 `Mes.slnx`、schema 初始化脚本、错误码规范。这个量级对熟悉框架的开发者在 2 人日内可达，但**属于估计，不是实测**
- **建议**：第二个真实模块（生产管理）开工时按本任务口径真实计时并回填，作为这一条的最终证据

## 4. 内核能力无模块自建实现

对 `src/Modules`（BaseData、Sample）静态核查：

| 检查 | 结果 |
| --- | --- |
| `IgnoreQueryFilters`、`SystemDbContext` | 0 处 |
| 自写 `tenant_id` 过滤（`TenantId ==`） | 0 处（仅有注释中的唯一索引名） |
| 自写数量舍入（`Math.Round` / `Floor` / `Ceiling`、`decimal.Round`） | 0 处；BOM 数量均调用内核 `QuantityRounding.Round` |
| 自建编码 / 状态机 / 公式 / 审批 / 打印 / 通知 / 日志 / 附件服务类 | 0 个；均经内核 `INumberingService`、状态机、`RecordService<T>`、`IAttachmentService`、`[Audited]`（13 处声明）等 |
| 自建缓存 / 后台作业（`IMemoryCache`、`IDistributedCache`、Hangfire、`BackgroundService`） | 0 处 |
| 模块边界、`[PlatformOperation]`、错误码、权限声明 | `Architecture.Tests` 通过 |

已记录的偏离：用户、部门等的手写页面与 ADR 0025、0048 的说明一致（后来多数已迁到通用记录页，ADR 0086、0087），不属于「自建内核能力」。

## 5. 未达成项与遗留

1. 空壳模块 2 人日无实测（第 3 节），转为第二个真实模块的计时要求
2. 完整 `dotnet format --verify-no-changes` 仍有 QA-204 记录的 5 处既有样式违规，CI 只跑 `whitespace`，未被拦住；本任务未改
3. 通知规则分区的真实业务验证要等有通知事件的业务模块出现后补（QA-402 说明）
4. 前端只有组件 / 单元测试，没有浏览器端到端用例（QA-302 说明）
