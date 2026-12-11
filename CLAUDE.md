# CLAUDE.md

This file provides guidance to Claude Code (claude.ai/code) when working with code in this repository.

## 开发前必读

**开始任何开发前，先阅读 `docs/standards/README.md`**，并按其中索引读取与本次改动相关的规范（01 后端、02 分支提交、03 评审清单、04 错误码、05 资源键、06 数据库、07 前端）。规范与方案文档冲突时以 `docs/standards/` 为准；对方案的偏离记录在 `docs/adr/`。

## 仓库现状

后端骨架、本地环境与后端 CI（BE-001～003）及前端骨架与前端 CI（FE-001、FE-002）已就绪；表单 / 列表 Schema 契约（CO-001）已定稿；多租户数据层（BE-004）已就绪（`Platform.Kernel.Data`，决策见 `docs/adr/0005`）；跨租户回归框架与 RLS 专项测试（QA-001、QA-002）已就绪（`tests/TenantIsolation.Tests`，决策见 `docs/adr/0006`）。统一错误响应、OpenAPI 与可观测性（BE-013）已就绪（`Platform.Kernel.Web`、`Platform.Observability`，决策见 `docs/adr/0007`）。手机号 + 验证码登录（BE-006）已就绪（`Platform.Identity`：OpenIddict，`POST /api/auth/sms-codes`、`POST /api/auth/token`（`grant_type=sms_code` / `refresh_token`）、`POST /api/auth/revoke`；平台层账号由 `ITenantUserAccountRegistry` 维护；开发环境验证码打印在日志里；决策见 `docs/adr/0008`）。元数据内核 MVP（BE-008）已就绪（`Platform.Kernel.Metadata`，决策见 `docs/adr/0009`）。API 客户端生成（FE-003）已就绪（`web/packages/api-client`，决策见 `docs/adr/0010`）。后台登录（FE-004）已就绪（会话与请求封装在 `packages/shared/src/http` 的 `createAuthSession`：令牌存 localStorage、临近过期或 401 时自动续期、写操作自动带 `X-Request-Id`、每个请求带 `X-Device-Id`；生成的客户端一律以 `session.http` 构造；登录页 `/login` 在 `apps/admin/src/platform/auth`；路由默认需要登录，`meta.public` 例外；决策见 `docs/adr/0019`）。外壳布局（FE-007）已就绪（后端 `GET /api/kernel/menus` 由各模块 `IAppModule.Menus` 组装菜单树、暂不按权限过滤，`GET /api/auth/me` 返回当前账号；前端 `platform/layout`：侧栏菜单（工作台 + 后端菜单 + 开发页）、顶部打码手机号与退出登录，数据在 Pinia `useShellStore`；组件取 API 客户端用 `useApi()`、取会话用 `useAuthSession()`，均由应用入口 `provide`；决策见 `docs/adr/0020`）。列表性能基线（QA-003）已就绪（`tests/Performance.Tests`：10 万行物料 + 自定义字段，16 个列表 / 筛选场景经真实宿主计时，P95 < 2 秒，另有单租户 100 万行的实测；默认跳过，`MES_RUN_PERF=1` 才执行，CI 为 `.github/workflows/perf-baseline.yml`；结果与发现记录在 `docs/qa/QA-003-列表查询性能基线.md`）。RLS 下自定义字段筛选走 GIN（QA-003 跟进）：业务库把 `jsonb_contains` 标为 LEAKPROOF（`deploy/postgres/init/02-leakproof-functions.sh`，需超级用户；`pg_upgrade` / 逻辑恢复后要重新执行），LEAKPROOF 名单由 `RlsLeakproofTests` 锁定，新增须安全评审；决策见 `docs/adr/0022`。Schema 表单渲染器 MVP（FE-005）已就绪（`apps/admin/src/platform/schema-form` 的 `SfForm`，值校验在 `packages/shared` 的 `validateFormValues`，与后端共用用例 `docs/contracts/samples/validation-cases.json`；决策见 `docs/adr/0011`）。Schema 表格渲染器 MVP（FE-006）已就绪（`apps/admin/src/platform/schema-table` 的 `SfTable`：列、筛选面板、远程排序、分页、列选择、导出；数据接口由页面以 `query` / `exportData` / `lookup` 函数传入；筛选条件组装在 `packages/shared` 的 `buildFilters`；决策见 `docs/adr/0012`）。Phase 0 物料样例对象（BE-012）已就绪（`basedata.material`：编码、名称、单位文本 + 自定义字段；`GET/PUT/DELETE /api/basedata/materials/{id}`、`POST /api/basedata/materials`，请求 / 响应为契约 §6 的 `SaveRecordRequest` / `RecordData`；`ext` 读写统一经内核 `ExtensionValues`；列表待 BE-010；决策见 `docs/adr/0013`）。表单 Schema 与服务端校验（BE-009）已就绪（`GET /api/kernel/form-schemas/{objectCode}?mode=create|edit|view`；Schema 由 `Platform.Kernel/Forms` 的 `FormSchemaBuilder` 产出，保存时模块调用 `FormSubmission.Validate` 按同一 Schema 校验，值规则 `FormValueValidator` 与前端共用 `validation-cases.json`；不可修改的预置字段在 `SystemFieldDefinition` 上标 `Immutable`；决策见 `docs/adr/0014`）。动态列表查询（BE-010）已就绪（`GET /api/kernel/list-schemas/{objectCode}`；模块经 `IDynamicListService.QueryAsync` 提供 `POST /api/{模块}/{资源}/query`，Dapper 参数化 SQL 在对象所属模块的 `TenantDbContext` 事务内执行，筛选 / 排序白名单即列表 Schema；物料查询 `POST /api/basedata/materials/query`；决策见 `docs/adr/0015`）。导出 Excel MVP（BE-011）已就绪（`Platform.Kernel.ImportExport`：MiniExcel，`MapListExport(路由, 对象代码)` 一行接入 `POST /api/{模块}/{资源}/export`，数据来自动态列表实现的 `IListSchemaProvider` / `IListRowSource`；表头取字段显示名、值导出显示文本；超过 `syncMaxRows` 暂返回 422 `kernel.export.too_many_rows`（任务中心 BE-301 后改为 202 异步）；物料导出 `POST /api/basedata/materials/export`；决策见 `docs/adr/0016`）。网关（BE-005）已就绪（`Platform.Gateway`：OpenIddict 校验端按宿主公钥做认证前置，默认需要令牌、匿名白名单只有登录接口与 `/health`；剥离外部传入的租户 / 身份 / 转发头；按租户 + 用户（匿名按 IP）限流，配置节 `Gateway:*`；宿主只信任来自网关的 `X-Forwarded-For`（`ForwardedHeaders:KnownProxies`）；宿主仍自行验 JWT；决策见 `docs/adr/0017`）。幂等与并发（BE-014）已就绪（实体实现 `IVersioned` 即把 `Version` 映射为 `xmin` 并发令牌，修改时 `TenantDbContext.ExpectVersion` 代入客户端版本，冲突抛 `ConcurrencyConflictException`、未捕获时全局返回 409 `common.concurrency.conflict`；所有访问租户数据的写方法端点按可选请求头 `X-Request-Id` 幂等（`Platform.Kernel.Idempotency`，PostgreSQL 表 `kernel.idempotent_request`，键含租户 + 用户，重复请求重放首次响应、进行中 409、内容不同 422），只读 POST（`…/query`、`…/export`）用 `.WithoutIdempotency("理由")` 豁免；决策见 `docs/adr/0018`）。FE-005 / FE-006 与真实接口的联调已完成（开发页 `/dev/basedata/material`：物料列表、筛选、导出、新增 / 编辑 / 删除；Schema 取用 `platform/api/schemas.ts` 的 `fetchFormSchema` / `fetchListSchema`，接口失败提示用 `platform/api/errors.ts` 的 `notifyError`，文件下载用 `platform/api/download.ts` 的 `saveFile`；决策见 `docs/adr/0021`）。字段管理页 MVP（FE-008）已就绪（开发页 `/dev/kernel/field_manage`：选业务对象、列出预置 + 自定义字段、新增 / 修改 / 删除自定义字段，勾选「可筛选」后物料列表的筛选条件即出现该字段；字段定义表单为手写的元表单，草稿 ↔ 请求与前端校验在 `modules/kernel/components/field-draft.ts`，规则与错误路径同后端 `CustomFieldValidator`；正式菜单随 FE-101；决策见 `docs/adr/0024`）。部门（BE-101）已就绪（`basedata.department`：`GET/POST /api/basedata/departments`、`GET/PUT/DELETE /api/basedata/departments/{id}`，带类型的 DTO 而非 Schema 记录；列表平铺返回全部部门，前端按 `parentId` 组树；禁止循环由 `DepartmentTree` + 租户级事务排他锁保证，上级用同 schema 外键兜底「有下级不可删」；负责人 / 「有用户不可删」经接缝 `IDepartmentUserDirectory`（BE-102 起由 `DepartmentUserDirectory` 实现）；决策见 `docs/adr/0025`）。用户（BE-102）已就绪（`basedata.app_user` + `app_user_department`：`GET/POST /api/basedata/users`、`GET/PUT /api/basedata/users/{id}`，带类型的 DTO；账号租户内唯一、手机号全平台唯一且新增后不可改，所属部门多选；停用 = 停用登录账号，无删除接口；每租户唯一的租户管理员（`is_tenant_admin`，部分唯一索引）只在开通租户时由 `OnTenantProvisionedAsync` → `ProvisionTenantAdminAsync` 自动生成（幂等，`TenantProvisionContext.AdminPhone`），不能停用 / 删除（`basedata.user.admin_protected`）；平台层登录账号经内核抽象 `Platform.Kernel.Accounts.ITenantUserAccountRegistry` 同步（接口已从 Identity 移入内核），保存用户与登记账号不在同一事务，靠回滚 + 补偿保证一致；`DepartmentUserDirectory` 取代 `NoUserDirectory`，部门负责人现可设置；`MesHostFactory` 现同时建平台层表，`dev.sh bootstrap` 同时补开发用户资料；决策见 `docs/adr/0026`）。用户数限制（BE-104）已就绪（启用用户数 ≤ 购买数：新增启用的用户 / 重新启用停用用户时，已用 ≥ 购买数返回 422 `basedata.user.limit_reached`；租户管理员不受限但占名额；检查前取租户级事务锁防并发超额；`GET /api/basedata/users/quota` 返回 `{used, limit, canAdd}`；购买数经内核抽象 `ITenantEntitlements` 取得，BE-402 前默认读配置 `Tenancy:UserLimit` / `Tenancy:UserLimits:{租户ID}`，未配置即不限制；决策见 `docs/adr/0027`）。权限内核（BE-106）已就绪（`Platform.Kernel.Permissions`，抽象在 `Platform.Kernel/Permissions`：`IPermissionService` / `IDataScopeProvider` / `IFieldAccessProvider` / `IRoleProvisioning` / `IOrganizationDirectory`；表在 `kernel` schema：`role`、`role_permission`、`role_user`、`role_data_scope`、`role_field_rule`；接口 `GET /api/kernel/permissions/me`、`GET /api/kernel/permissions/catalog`、`GET/POST /api/kernel/roles`、`GET/PUT/DELETE /api/kernel/roles/{id}`、`POST …/copy`、`PUT …/users`。功能权限用端点扩展 `.RequirePermission(code)`（`Platform.Kernel.Web`，403 `perm.function.denied`），权限项由模块 `IAppModule.Permissions` 声明（`PermissionDefinition.PresetRoles` 指定默认拥有它的预置角色），内核自带 `kernel.role.view/manage`、`kernel.field.manage`；每个请求重新读库，变更即时生效；租户管理员预置角色隐含全部权限，开通租户时由基础资料建预置角色（`admin` / `process_engineer` / `shop_supervisor` / `shop_worker`，不可改、可复制）并把管理员放进 `admin`；数据范围本人 / 所属部门 / 所属部门及下级 / 全部、多角色多部门取并集，目前作用于用户与部门（范围外按 ID 访问返回 404，模块经 `IAppModule.DataScopeObjects` 声明可设范围的对象）；字段权限隐藏 / 只读、多角色取最宽松，经 `ObjectFieldSet.Apply(FieldAccess)` 对表单 Schema、列表 Schema、导出、保存校验同时生效；`GET /api/kernel/menus` 按权限过滤；`DevBootstrap` 同样建预置角色并把开发租户管理员放进 `admin`；测试宿主默认放行一切权限，权限专项测试用 `fixture.CreateClient(…, enforcePermissions: true)`；决策见 `docs/adr/0028`）。编码规则（BE-107）已就绪（`Platform.Kernel.Numbering`，抽象在 `Platform.Kernel/Numbering`：`INumberingService`（`NextAsync` / `NextBatchAsync` / `ResolveCodeAsync`）；模块经 `IAppModule.NumberingObjects` 声明可配置规则的对象与分类键；表 `kernel.numbering_rule`、`kernel.numbering_counter`；规则由前缀 / 日期 / 分类 / 流水分段组成，流水按「其余分段渲染结果 + 重置周期」独立计数，取号为独立短事务里的原子 upsert，不重号、回滚也不退号；接口 `GET /api/kernel/numbering/objects[/{objectCode}]`、`PUT …/{objectCode}/rule`、`POST …/{objectCode}/preview`，权限 `kernel.numbering.view/manage`；决策见 `docs/adr/0029`）。物料分类（BE-114）已就绪（`basedata.material_category`：`GET/POST /api/basedata/material-categories`、`GET/PUT/DELETE …/{id}`，带类型的 DTO，列表平铺、前端按 `parentId` 组树；编码租户内唯一、创建后不可改，并按编码规则对象 `basedata.material_category` 自动生成 / 手工输入；`codeSegment` 是物料编码规则分类段的取值（空则用分类编码，BE-115 接入）；禁止循环与树锁同部门，共用 `TreeRules`；有子分类不可删，有物料不可删经接缝 `IMaterialCategoryUsage`（BE-115 前默认无物料）；决策见 `docs/adr/0030`）。计量单位与舍入（BE-113）已就绪（内核 `Platform.Kernel/Quantities/QuantityRounding.Round(值, 位数, RoundingRule)` 是全系统唯一的数量舍入实现，业务代码不得自写 `Math.Round`；`basedata.unit`：`GET/POST /api/basedata/units`、`GET/PUT/DELETE …/{id}`，编码租户内唯一创建后不可改、精度 0–6、取舍规则 `half_up/up/down`、启用 / 停用，`Unit.Round` 按单位规则取整；开通租户（与 DevBootstrap）预置常用单位且不覆盖租户修改；被物料使用不可删经接缝 `IUnitUsage`（BE-115 接入）；决策见 `docs/adr/0031`）。物料（BE-115）已就绪（`basedata.material` 仍是 Schema 记录对象，预置字段 `code / name / spec / categoryId / materialType / uomId / status`；内核支持预置的引用字段（`SystemFieldDefinition.Reference`，契约 §3.4），引用字段显示名由各模块实现的 `IReferenceDisplayResolver` 解析并放进 `RecordData.Display`（列表、导出同样）；候选项接口 `GET /api/basedata/material-categories/lookup`、`/units/lookup`（`LookupResponse`；单位只含启用的）；编码按编码规则（手工时必填、分类段取所选分类的编码段）；分类 / 单位须存在，新选单位须启用，同 schema 外键 RESTRICT 兜底，被物料使用的分类 / 单位不可删（`IMaterialCategoryUsage` / `IUnitUsage` 已是真实实现）；单位被 BOM / 工艺路线 / 单据引用后不可改经接缝 `IMaterialReferences`（M2 前默认无引用，错误码 `basedata.material.unit_locked`）；默认工艺路线、图片 / 图纸待 M2 / BE-109；决策见 `docs/adr/0032`）。操作日志（BE-108）已就绪（`Platform.Kernel.AuditLog`，表 `kernel.audit_log`：租户 RLS + 数据库触发器强制只追加（拒绝 UPDATE / DELETE / TRUNCATE，对属主同样生效）、永久保留；实体标 `[Audited(对象代码, Category, LabelProperty)]`（`BuildingBlocks.Auditing`）后，数据层 `AuditSaveChangesInterceptor` 与业务写入同事务记录新增 / 修改 / 删除及变化字段的前后值（自定义字段键 `ext.{编码}`），新业务对象只需加特性，保存必须在事务内；角色变更经 `RoleAudit` 记 `permission` 日志，手写日志用 `TenantDbContext.WriteAuditAsync`（同事务）或 `IAuditLog`（独立事务，`WriteForAsync` 可指定租户）；登录（`auth`）、导出（`import_export`）已记；接口 `GET /api/kernel/audit-logs`（分类 / 动作 / 对象 / 操作人 / 时间 / 关键字，分页）与 `GET /api/kernel/audit-logs/records/{objectCode}/{recordId}`（单据变更记录），权限 `kernel.audit.view`；决策见 `docs/adr/0033`）。自定义字段完整（BE-110，部分）已就绪（自定义字段可建「引用」类型：请求带 `referenceObject`，目标由模块经 `IAppModule.ReferenceTargets` 声明、`GET /api/kernel/reference-targets` 列出，类型与目标创建后不可改；保存时模块在合并 `ext` 后调 `ReferenceExistence.CheckAsync` 校验被引用记录存在、`DisplayAsync` 取显示名，列表 / 导出的 `display` 键为 `ext.{编码}`；附件待 BE-109、计算字段待 BE-202、生成列提取待有使用数据后另议；决策见 `docs/adr/0034`）。列表视图（BE-112）已就绪（`GET|POST /api/kernel/list-views/{objectCode}`、`PUT|DELETE …/{id}`，表 `kernel.list_view`：个人视图任何登录用户可存且只有本人可见，公共视图需要权限 `kernel.listview.publish` 且租户内全员可读；保存时按当前用户的列表 Schema 校验列 / 筛选 / 排序，读取原样返回（失效字段由前端丢弃）；响应带 `version` 与 `editable`；重名 422 `kernel.list_view.name_duplicated`；决策见 `docs/adr/0035`）。动态菜单与按钮权限（FE-101）已就绪（菜单路由按约定映射页面 key：`/<模块>/<对象>[/<页面>]` ↔ `<模块>.<对象>.<页面>`，页面缺省 `list`，路由连字符对应下划线；`router/dynamic-routes.ts` 在路由守卫里先加载外壳数据（用户、菜单、`GET /api/kernel/permissions/me`），再把菜单里有、且模块已登记的页面装配为外壳子路由，深链接 / 刷新直达，回登录页移除并清空；权限在 Pinia `usePermissionStore`（`can` / `canAny`），按钮级权限用全局指令 `v-permission="'码'"`（数组为满足任意一项，无权限隐藏）；字段可见性仍由后端 Schema 决定；决策见 `docs/adr/0036`）。部门管理页（FE-102）已就绪（页面 key `basedata.department.list`、菜单路由 `/basedata/department`，后端 `BaseDataModule.Menus` 已声明「基础资料 → 部门」并按 `basedata.department.view` 过滤；树形列表（`pages/department-tree.ts` 组树 / 搜索过滤 / 排除自己与下级）、新增下级、修改（`DepartmentFormDialog`：编码创建后不可改、上级树选择、负责人远程搜索启用用户、409 冲突可重新加载）、删除（有下级 / 有用户由后端拒绝并提示）；按钮用 `v-permission`；部门是带类型 DTO，故为手写页而非 Schema 渲染，见 ADR 0025 #1；决策见 `docs/adr/0037`）。编码规则配置页（FE-105）已就绪（页面 key `kernel.numbering.list`、菜单路由 `/kernel/numbering`；内核不是 `IAppModule`，自带菜单在 `Platform.Kernel/Permissions/KernelMenus`（系统设置 → 编码规则，权限 `kernel.numbering.view`），与各模块菜单一并下发；左侧选对象、右侧选编码方式并编辑分段（前缀 / 日期 / 分类 / 流水，上下移动与增删），草稿校验与保存请求在 `modules/kernel/components/numbering-draft.ts`（规则与路径同后端 `NumberFormat`），预览调 `previewNumbering` 不占号，保存带 `version`、409 可重新加载，保存按钮用 `v-permission="'kernel.numbering.manage'"`；决策见 `docs/adr/0038`）。用户管理页（FE-103，换绑手机号待 BE-103）已就绪（页面 key `basedata.user.list`、菜单路由 `/basedata/user`，后端菜单 `basedata.user` 按 `basedata.user.view` 过滤；分页列表按关键字 / 部门 / 状态筛选，显示「已用 / 购买」（`getUserQuota`），满额时「新增」禁用并提示，启用 / 停用由 `updateUser` 以原资料只改 `isEnabled`（停用需确认，重新启用满额由后端 `basedata.user.limit_reached` 拒绝并提示），租户管理员无启用 / 停用按钮；`UserFormDialog`：账号与手机号创建后不可改，所属部门树形多选；决策见 `docs/adr/0039`）。角色与权限配置页（FE-104）已就绪（页面 key `kernel.role.list`、菜单路由 `/kernel/role`（`KernelMenus`，权限 `kernel.role.view`）；左侧角色列表（预置角色带标记、只读，只能「复制为新角色」），右侧页签：基本信息、功能权限树（`permission-model.ts` 把权限目录按「模块 → 对象 → 动作」分组，对象行可整行勾选）、数据范围（默认范围 + 逐对象覆盖，空 = 跟随默认）、字段权限（选对象逐字段设可编辑 / 只读 / 隐藏，必填预置字段不可隐藏）、成员（多选启用用户，单独保存 `setRoleUsers`）；状态与动作在 `components/useRoleEditor.ts`，保存带 `version`、409 可重新加载；对象显示名资源键 `object.<对象代码>`；按钮用 `v-permission="'kernel.role.manage'"`；决策见 `docs/adr/0040`）。列表视图前端（FE-109）已就绪（`SfTable` 新增可选属性 `views: TableViews`（`platform/schema-table/types.ts`），页面用 `platform/api/list-views.ts` 的 `listViewSource(api, 对象代码)` 接 `/api/kernel/list-views`；`SfViewBar` 切换默认 / 公共 / 个人视图、保存（覆盖当前可编辑视图）、另存为（公共范围需 `kernel.listview.publish`）、删除；列设置 `SfColumnPicker` 改为有序的 `ListColumn[]`（勾选显示、上下移动、冻结左 / 右、恢复默认），列宽由表头拖拽记入；视图内容 = 列 + 筛选 + 排序，应用时按 `reconcileView` 静默丢弃已不存在 / 不可用的字段（契约 §5.3）；`MaterialDevPage` 已接入；决策见 `docs/adr/0041`）。表单完整（BE-111，明细子表待 M2）已就绪（表单设计 `kernel.form_definition`：列数、分组、字段顺序、`hidden` / `readonly` / `span` / `defaultValue`，布局类型 `FormLayout` 在 `Platform.Kernel/Forms`，`FormSchemaBuilder.Build(字段清单, 模式, layout?)` 应用；一对象多套表单，用户的角色命中即用、多套取最早创建、否则取默认表单、再否则内置默认，选择经 `IFormLayoutProvider.ResolveAsync`，表单 Schema 接口与模块保存校验共用（模块调 `FormSubmission.Validate` 前须按同一布局产出 Schema，范本 `MaterialService`）；角色经内核抽象 `IRoleDirectory`；管理接口 `/api/kernel/business-objects/{objectCode}/forms[/{id}]`，权限 `kernel.form.manage`，必填字段隐藏须有默认值；决策见 `docs/adr/0043`）。附件（BE-109）已就绪（`Platform.Kernel.Attachments`，抽象在 `Platform.Kernel/Attachments`：`IObjectStorage` / `IAttachmentService` / `AttachmentObjectDefinition`；模块经 `IAppModule.AttachmentObjects` 声明可挂附件的对象、查看 / 上传权限、`Accept` 与 `MaxSizeMb`（默认白名单 + 20MB）；表 `kernel.attachment` 只存元信息，文件在 MinIO（`AWSSDK.S3`，配置节 `Storage:*`，`PublicEndpoint` 可选）；流程 `POST /api/kernel/attachments/uploads`（返回预签名 PUT 地址）→ 浏览器直传 → `POST …/{id}/complete`（核对对象大小）→ `GET …/{id}/download-url`（5 分钟，仅光栅图片可 `inline` 预览）；单据保存时调 `IAttachmentService.CheckAsync` 校验附件 ID；测试宿主用 `Platform.Testing.InMemoryObjectStorage` 替代对象存储；物料已声明；附件字段类型挂接待 BE-110 余下部分、孤儿清理与引用计数待 BE-301 / BE-110；决策见 `docs/adr/0044`）。操作日志前端（FE-106）已就绪（`platform/audit`：`RecordChangeLog`（单据详情「变更记录」时间线，按 `objectCode` + `recordId` 取 `getRecordAuditLogs`，分页）、`RecordChangeDrawer`（抽屉封装，列表页行操作用，需 `v-permission="'kernel.audit.view'"`）、`AuditChanges`（字段名 / 旧值 → 新值）；操作人 ID 经 `useUserNames` 解析姓名并缓存、字段键经 `useFieldLabels` 取对象字段清单显示名（取不到退回约定键 `field.<对象>.<蛇形键>` 再退回字段键）；全局日志页 `kernel.audit.list`（路由 `/kernel/audit`，`KernelMenus`，权限 `kernel.audit.view`）按分类 / 动作 / 对象 / 操作人 / 时间 / 关键字筛选，展开行看字段变化；部门页与物料开发页已有「变更记录」行操作；决策见 `docs/adr/0042`）。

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

| 文件 | 用途 |
| --- | --- |
| `docs/多租户_ERP_框架设计与生产管理模块方案.md` | 技术方案（架构、多租户、模块机制、内核能力、实施路径），引用时用章节号 § |
| `docs/PRD_平台与基础资料_V0.1.md` | Phase 0/1 需求，编号 F-A（账号）/ F-K（内核）/ F-O（运营）/ F-B（基础资料）/ NF；第 10 节「已确认」是产品已拍板的决定 |
| `task.md` | 开发任务计划：PRE / BE / FE / QA 编号、里程碑 M0–M4、依赖与验收；完成任务后更新状态勾选 |
| `docs/contracts/schema-contract.md` | 表单 / 列表 Schema 契约（CO-001）：C# 类型在 `Platform.Kernel/Schemas`，TS 类型在 `packages/shared/src/schema`，样例在 `docs/contracts/samples/`（两端测试共用）；修改须前后端共同评审 |
| `docs/standards/` | 工程规范（必读） |
| `docs/adr/` | 架构决策记录 |
| `deploy/README.md` | 本地开发环境：端口、账号、数据库角色 |
| `docs/qa/` | 测试与验收记录（如 QA-003 性能基线） |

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
