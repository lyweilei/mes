# ADR 0086：部门、计量单位、物料分类是否改为 Schema 记录的评估

- 状态：评估结论；计量单位已按 §3.1 迁移（见 §6），物料分类、部门未实施
- 日期：2026-12-18
- 关联：ADR 0025（部门）、0084、0085（§1 把这三者判为「不适用，是另一种契约」，本文重新评估）；PRD §F-B 通用规则、F-B01 / F-B02 / F-B07

本评估基于阅读 `DepartmentService`（306 行）、`UnitService`（248）、`MaterialCategoryService`（264）、各自的契约 / 接口 / 前端页面与既有测试，**没有写原型**；行数与工作量是估算，未计时。

## 1. 先纠正 ADR 0085 的一个说法

ADR 0085 说它们「不是重复，是另一种契约」。这个说法**只对了一半**：

- ADR 0025 当初不用 Schema 记录的**主因**是「内核预置字段不支持 `reference` 类型」。这个前提已经不成立：物料的分类 / 单位、设备的设备类型、工序子表的用户 / 不良品项都是预置引用字段，`RecordService` 也已有引用检查与显示名钩子。
- 真正仍然成立的差异只有三点：**树形**、**部门的数据范围**、**单位的数值 / 布尔字段**。其余（编码、并发、重复编码、引用检查、被引用不可删）正是基类已覆盖的。

## 2. PRD 要求与现状的差距（评估的真正动因）

PRD §F-B 通用规则：「所有基础资料对象统一具备：自定义字段、动态表单、列表筛选与视图、导入导出、操作日志、权限控制」。现状：

| 能力 | 计量单位 | 物料分类 | 部门 |
| --- | --- | --- | --- |
| 自定义字段（`ext`、业务对象登记） | 无 | 无 | 无（ADR 0025 明确「待 BE-110 后补」） |
| 动态表单 / 列表 Schema、筛选与视图 | 无（前端手写页） | 无 | 无 |
| 导入 / 导出 | 无 | 无 | 无 |
| 操作日志 | 有（`[Audited]`） | 有 | 有 |
| 权限项 | 有 | 有 | 有 |
| 编码规则 | 手工 | 有（`NumberingObjects`） | PRD 写「可按编码规则生成」，**未接** |

所以这三个对象与 PRD 有真实缺口，不是「要不要统一」的审美问题。**不改成 Schema 记录，也可以单独给它们补 `ext` 与导入导出，但那等于在 DTO 契约上重做一遍 Schema 记录已有的东西。**

## 3. 逐个评估

### 3.1 计量单位：建议迁移（最容易，收益明确）

- 字段：编码、名称、精度位数（整数 0–6）、取舍规则（三选一）、启用状态。无树、无数据范围。
- 基类能覆盖：读写、校验、编码、并发、重复编码、被物料使用不可删（`CheckDeletableAsync`）、列表、导出。
- 缺口（都小）：
  1. `RecordInputKind` 只有 `Text` / `Reference`，**要加 `Integer`**（精度位数）；布尔不需要——`isEnabled` 可按设备的做法映射成 `status` 选项字段（`enabled` / `disabled`），存储列不变。
  2. 保留自有逻辑：`LookupAsync`、开通租户预置 `DefaultUnits`（`EnsureDefaultUnitsAsync`）、物料侧对单位的读取（走仓储，不受影响）。
- 对外契约变化：`UnitDto` / `SaveUnitRequest` → `RecordData` / `SaveRecordRequest`；`GET /units`（全量列表）改为 `query`（分页）；需要重新生成 API 客户端，`UnitListPage` 改为 `recordPage(...)` 配置（FE-406 已具备）。**全量列表接口是否还有其他调用方**需要实施时逐个核对（目前仅见单位页自身）。
- 估算：`UnitService` 248 → 约 110 行；前端页面 181 行 → 一份配置；`UnitApiTests`（159 行）要按新契约重写。约 1–1.5 人日。
- 收益：自定义字段、导入导出、列表筛选 / 视图、字段权限一次到位。

### 3.2 物料分类：可以迁移，但要先做通用记录页的「树」模式

- 字段：编码（有编码规则）、名称、上级分类（引用自身）、编码分类段（文本，格式校验）。
- 基类能覆盖：编码规则（物料分类已在 `NumberingObjects`）、校验、并发、重复编码；`CheckReferencesAsync`（上级存在、**循环判定 + 取租户级排他锁**，在事务内，现有钩子够用）、`CheckDeletableAsync`（有子分类或物料）、`TranslateSaveFailure`（上级被并发删除 / 下级被并发新增的外键兜底）。
- 缺口：
  1. **前端树形展示**：`RecordListPage` 只有平铺分页表格，分类页现在是「全量列表 + `parentId` 组树」。要么给记录页加 `tree` 模式（一次取全量、按 `parentId` 组树、搜索展开路径），要么分类页保留手写树页但表单 / 数据走 Schema 记录。前者约 1–1.5 人日且部门可复用；后者省事但失去统一。
  2. 全量列表：`query` 要能一次取回全部（树必须看到全貌）。需要确认动态列表的最大页大小，必要时给对象声明「树对象不分页」。
- 估算：后端 264 → 约 130 行（0.5–1 人日）；前端树模式 1–1.5 人日；`MaterialCategoryApiTests`（261 行）按新契约重写，含并发循环用例。
- 风险：分类被物料的编码分类段、导入引用解析（`ImportReferenceResolver`）使用；这些走仓储，不受影响，但迁移时要跑 `ImportApiTests`。

### 3.3 部门：**暂不建议迁移**（风险与收益不匹配，除非先补内核）

在 3.2 的树缺口之外，部门多出三件事：

1. **数据范围**：部门列表 / 详情 / 修改 / 删除都要经 `IDataScopeProvider` 过滤，范围外按 ID 返回 404（`DepartmentService.GetVisibilityAsync`）。`RecordService` 的 `GetAsync` / `QueryAsync` / `Update` / `Delete` 与内核动态列表**都不做数据范围过滤**（动态列表里没有数据范围代码），要先给基类加「可见性」接缝、给动态列表加按部门列过滤——这是内核能力，不是部门的问题，范围大。
2. **用户目录依赖**：负责人须存在且新选不能停用、删除前「有用户不可删」，现在经 `IDepartmentUserDirectory` 接缝；可以放进 `CheckReferencesAsync` / `CheckDeletableAsync`，不难，但负责人要成为预置引用字段，需给「用户」登记引用目标（`ReferenceTargets` 里已有 `UserObject`，但它的 lookup 地址是工序的报工用户候选，语义不同，要另行确认）。
3. **被依赖得最多**：`listDepartments`（全量）被用户页、审批流页使用，`/me/departments` 被提交审批使用，数据范围与审批「部门负责人」节点都依赖部门数据。契约变化会波及这些页面与权限评估相关测试（`DepartmentApiTests` 269 行、`MyDepartmentApiTests`、跨租户用例）。

结论：部门要补的 PRD 缺口（自定义字段、导入导出、编码规则）可以**以更小的方式**先补——例如只给部门加 `ext` 与导入，不动接口形态——或等「基类可见性接缝」做完再迁。现在迁移会把数据范围这个最容易出安全问题的逻辑改动夹在一次大重构里。

## 4. 建议顺序与取舍

1. **计量单位**：先做。内核加 `RecordInputKind.Integer`，迁移 + 前端改配置。
2. **物料分类**：第二步。先给通用记录页加「树」模式（一次取全量、按 `parentId` 组树），再迁移；树模式做完后，部门的前端也能复用。
3. **部门**：暂缓。先决条件是内核的「记录可见性（数据范围）」接缝与动态列表的部门范围过滤；在此之前，若 PRD 缺口必须补，用 DTO 路线加 `ext` / 导入，不要为迁移而迁移。

## 5. 没有做的事 / 需要确认的前提

- 没有写原型，行数与人天是粗估，未经计时。
- 需要产品确认：单位 / 分类的全量列表接口改成分页 `query` 是否可接受（树必须能一次取全）。
- 是否把「部门可按编码规则生成」「部门自定义字段 / 导入导出」排进 M1，由产品定；它们是 PRD 缺口，与是否迁移无关。
- ADR 0025 的 #1 理由已过时（预置引用字段现已支持）；它的其余决定（树形全量列表、循环判定加锁、停用不级联等）仍有效，迁移时要整体保留。

## 6. 计量单位迁移结果（已实施）

- **后端**：`UnitService` 248 → 约 165 行（含开通租户预置单位与候选项），继承 `RecordService<Unit>`；`Unit` 实体加 `Ext`（自定义字段）。接口改为 `query` / `export` / `GET|POST|PUT|DELETE` 记录形态，**删除了 `GET /units` 全量列表与 `UnitDto`**；已登记业务对象（精度位数整数 0–6、取舍规则三选一、状态）、编码规则（缺省手工）、附件对象与导出权限 `basedata.unit.export`。
- **内核**：`RecordInputKind` 新增 `WholeNumber`、`RecordValues.WholeNumber()`（JSON 整数；非整数 → 400 `common.request.invalid`，范围由 Schema 规则 0–6 校验）。
- **与评估的偏差（物理表变化，需要注意）**：评估时设想「状态映射到布尔列、存储不变」，实施时发现内核动态列表按预置字段名直接查同名列（`status`），没有「字段 → 列」的映射，所以改成与设备类型一致的 `status` 文本列（`active` / `disabled`），**`basedata.unit` 表的 `is_enabled` 列改为 `status` 并新增 `ext jsonb`**。仓库目前没有迁移执行器（开发库由 `./deploy/dev.sh bootstrap` 建表，数据卷需 `reset`），生产环境上线前要补迁移：`ALTER TABLE basedata.unit ADD COLUMN status text, ADD COLUMN ext jsonb ...; UPDATE ... SET status = CASE WHEN is_enabled THEN 'active' ELSE 'disabled' END; DROP COLUMN is_enabled;` 以及 GIN 索引 `gx_unit_ext`。
- **前端**：`UnitListPage`（181 行）、`UnitFormDialog` 及其规格删除，改为 `recordPage(unitPage)` 配置；API 客户端重新生成。
- **受影响的其他测试**：凡是通过接口造单位的测试（物料 / BOM / 工艺路线 / 导入 / 跨租户 / 幂等 / 租户订阅）都改为新契约；直接 `INSERT INTO basedata.unit` 的 RLS 与性能测试改写了列。`GET /units` 作为「模块是否启用」探针的租户订阅测试改用 `/units/lookup`。
- **回归**：`BaseData.IntegrationTests` 308 通过 / 1 跳过、`TenantIsolation.Tests` 262、`Sample.IntegrationTests` 12、`Platform.TenantManagement.IntegrationTests` 53、架构 33、`BaseData.UnitTests` 118、`Platform.Kernel.UnitTests` 384、前端 admin 534 / shared 341 / ops 69 / wechat 8 / api-client 21，lint / typecheck / build 通过（集成测试用本机 PostgreSQL 代替 Docker）。
- **没有验证**：没在浏览器里看过迁移后的单位页；导入（单位没有导入对象，本次也没加）；`status` 之外的取舍规则标签在 UI 中的呈现靠 Schema 选项资源键，未目测。

## 7. 物料分类迁移结果（已实施）

- **后端**：`MaterialCategoryService` 264 → 约 120 行，继承 `RecordService<MaterialCategory>`；`MaterialCategory` 加 `Ext`，属性 `ParentCategoryId` 改名 `ParentId`。上级存在性与「不能是自己或自己的下级」（改上级前先 `LockTreeAsync`、再 `TreeRules.WouldCreateCycle`）在 `CheckReferencesAsync`；有子分类 / 有物料不可删在 `CheckDeletableAsync`；并发下的外键冲突在 `TranslateSaveFailure`（新增 / 修改 → `validation.reference_invalid`，删除 → `has_children`，仓储按实体状态区分 `MaterialCategoryRelationViolatedException` 与新增的 `MaterialCategoryChildrenAppearedException`）。接口改为 `query` / `export` / 记录读写，**删除 `GET /material-categories` 全量列表与 `MaterialCategoryDto`**；`lookup` 保留。已登记业务对象（编码不可改、名称必填、上级为指向自身的引用字段、编码分类段带 `^[A-Za-z0-9_\-./]+$` 与最长 30）、附件对象与导出权限 `basedata.material_category.export`。
- **内核无需改动**：评估时担心的「一次取全部」用既有分页即可（单页上限 200，前端循环取到 `total`）。
- **与评估的偏差（物理表变化）**：内核动态列表按字段名直接查同名列，字段 `parentId` 对应列 `parent_id`，所以 **`basedata.material_category` 的 `parent_category_id` 列改名 `parent_id`（外键 `fk_material_category_parent_id`、索引 `ix_material_category_parent_id` 随之改名），并新增 `ext jsonb` 与 GIN 索引 `gx_material_category_ext`**。仓库仍没有迁移执行器，生产上线前需补：`ALTER TABLE basedata.material_category RENAME COLUMN parent_category_id TO parent_id; ALTER TABLE ... RENAME CONSTRAINT fk_material_category_parent_category_id TO fk_material_category_parent_id; ALTER INDEX ix_material_category_parent_category_id RENAME TO ix_material_category_parent_id; ALTER TABLE ... ADD COLUMN ext jsonb NOT NULL DEFAULT '{}'; CREATE INDEX gx_material_category_ext ON ... USING gin (ext);`。
- **前端**：`platform/record-page` 新增树形模式：`RecordPageConfig.tree = { parentField, columns? }` 时 `recordPage()` 用 `RecordTreePage`（分页取全部、`record-tree.ts` 按上级组树、搜索展开命中路径、「新增下级」通过 `RecordFormDialog` 的 `initialValues` 预填上级）。`MaterialCategoryListPage`、`MaterialCategoryFormDialog`、`category-tree` 及其规格删除，改为 `recordPage(materialCategoryPage)`；编辑时上级下拉暂不排除自己与下级（后端会以 `circular_parent` 拒绝），旧表单的这一前端排除没有保留。
- **受影响的其他测试**：凡是通过接口造分类的测试（物料引用 / 编码并发 / M1 验收 / 跨租户）改为 `{ values: … }`；`AttachmentApiTests` 的「未登记附件对象」改用 `basedata.routing`；分类跨租户规格新增 `query`、`export` 用例并去掉全量列表用例。
- **回归**：`BaseData.IntegrationTests` 311（310 通过 / 1 跳过）、`TenantIsolation.Tests` 263、`Sample.IntegrationTests` 12、`Platform.TenantManagement.IntegrationTests` 53、架构 33、`BaseData.UnitTests` 118、`Platform.Kernel.UnitTests` 384、前端 admin 535（含新增 `RecordTreePage` 与 `record-tree` 规格）/ shared 341 / ops 69 / wechat 8 / api-client 21，lint / typecheck 通过（集成测试用本机 PostgreSQL 代替 Docker）。
- **没有验证**：没在浏览器里看过树形页；分类数量很大（数千）时一次全量加载的耗时未测。

## 8. 部门迁移结果（已实施，推翻 §3.3 的「暂不迁移」）

§3.3 的前提是先补「基类可见性接缝」。这次先补内核，再迁移，数据范围这块没有夹在大重构里：

- **内核：数据范围接缝**。新增 `IListRowScope`（`Platform.Kernel/Lists`）：对象登记后，① 内核动态列表的查询与导出（`DynamicListService`，`ListQuerySqlBuilder` 新增 `restrictToIds` → `t."id" = ANY(@ids)`）只返回可见行；② `RecordService` 的 `GetAsync` / `UpdateAsync` / `DeleteAsync` 经 `IsVisibleAsync` 对范围外的记录返回 404。`GetVisibleIdsAsync` 返回 `null` 表示不受限、空集表示什么都看不到。`RecordServiceDependencies` 因此多一个构造参数。没登记的对象行为不变。
- **部门**：`DepartmentService` 继承 `RecordService<Department>`；`DepartmentRowScope` 提供可见部门 = 数据范围内的部门 ∪（范围含「本人」时）自己所属的部门，与原 `GetVisibilityAsync` 同一规则。上级 / 负责人存在、新选的不能是停用的、循环判定（先锁树）在 `CheckReferencesAsync`；有下级 / 有用户不可删在 `CheckDeletableAsync`；外键并发冲突在 `TranslateSaveFailure`（`DepartmentRelationViolatedException` / 新增的 `DepartmentChildrenAppearedException`）。负责人为引用用户的预置字段，候选用已有的 `/users/lookup`。
- **接口**：增删改与列表变成记录形态（`query` / `export` / 记录读写 / 新增 `lookup`，候选项也限数据范围内）；**保留 `GET /departments`**（精简 `DepartmentDto`，数据范围内，平铺），因为用户页、用户表单、审批流两处编辑器、提交审批选部门这几处选择器依赖它的全量列表，本次不动它们；`/me/departments` 不变。删除 `SaveDepartmentRequest`。新增导出权限 `basedata.department.export`、附件对象、编码规则对象、引用目标与显示名解析器。
- **与评估的偏差（物理表变化）**：`basedata.department` 表 `is_enabled` 改为 `status` 文本列（`active` / `disabled`）、`parent_department_id` 列改名 `parent_id`（实体属性仍叫 `ParentDepartmentId`，仅列名映射）、新增 `ext jsonb` 与 GIN 索引 `gx_department_ext`。生产上线前需补迁移：`ALTER TABLE basedata.department RENAME COLUMN parent_department_id TO parent_id; ADD COLUMN status text; UPDATE ... SET status = CASE WHEN is_enabled THEN 'active' ELSE 'disabled' END; ALTER COLUMN status SET NOT NULL; DROP COLUMN is_enabled; ADD COLUMN ext jsonb NOT NULL DEFAULT '{}'; CREATE INDEX gx_department_ext ON basedata.department USING gin (ext);`。外键 / 索引名未改。
- **前端**：`DepartmentListPage`、`DepartmentFormDialog` 及规格删除，改为 `recordPage(departmentPage)`（沿用 §7 的树形模式）；`department-tree.ts` 仍被用户页 / 用户表单使用，保留。
- **受影响的测试**：凡是通过接口造 / 改部门的测试改为 `{ values: … }` 与 `status`；`BaseData.UnitTests/DepartmentServiceTests`（用替身测用户目录规则，服务改成基类后无法这样构造）删除，规则改由集成测试覆盖（负责人不存在 / 已停用 / 展示名、有用户不可删）；新增范围外 `query` / `lookup` / 修改 / 删除的数据范围用例与跨租户 `query` / `lookup` / `export` 用例。
- **回归**：`BaseData.IntegrationTests` 314（313 通过 / 1 跳过）、`TenantIsolation.Tests` 266、`Sample.IntegrationTests` 12、`Platform.TenantManagement.IntegrationTests` 53、架构 33、`BaseData.UnitTests` 114、`Platform.Kernel.UnitTests` 384、前端 admin 528 / lint / typecheck / build 通过（集成测试用本机 PostgreSQL 代替 Docker）。`Platform.Kernel.Metadata.IntegrationTests` 21 个用例在本次改动前的 HEAD 上就全部失败（测试夹具缺 `INumberingService` 注册），与本次无关，未处理。
- **没有验证**：没在浏览器里看过部门树页；动态列表的 `ANY(@ids)` 在可见部门数很大时的性能未测；审批流「部门负责人」节点、用户页部门筛选只靠既有集成 / 单元测试覆盖，没单独回归；数据范围只对部门接入，用户列表仍是自有实现。

