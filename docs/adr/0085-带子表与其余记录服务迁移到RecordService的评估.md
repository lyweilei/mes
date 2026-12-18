# ADR 0085：其余记录服务迁移到 `RecordService` 的评估

- 状态：评估结论（未实施）
- 日期：2026-12-18
- 关联：ADR 0084；`src/Modules/BaseData/BaseData.Application/*/`

本评估基于对各服务源码的逐段阅读，**没有写原型**；行数节省是按差异点估算，不是实测。

## 1. 逐个服务的结论

| 服务（行数） | 契约形态 | 基类已覆盖 | 还缺什么 | 估算迁移后 | 结论 |
| --- | --- | --- | --- | --- | --- |
| 物料 `MaterialService`（558） | Schema 记录，无子表 | 取字段、校验、自定义字段、附件、并发、重复编码、列表、导出 | ① 新增时编码规则要带「分类段」上下文（`NumberingContext`，分类须先在事务里查出）；② 记录 `attrs`（单位精度 / 舍入）；③ 修改时「被引用不可改单位」与引用解析的先后顺序（现有 `CheckReferencesAsync` 在编码取号**之前**执行，物料要先解析分类才能取号，顺序已吻合）；`LookupAsync` 留在子类 | 约 230 行（省约 330） | **建议迁移**：只需给基类加两个钩子（编码上下文、记录附加属性），改动小、有 `MaterialApiTests` / `MaterialCodeConcurrencyTests` / `MaterialReferenceTests` 等大量既有用例兜底 |
| 工序 `ProcessService`（741） | Schema 记录 + 两个「选择器子表」（报工用户、不良品项） | 同上的表头部分（约 55%） | 子表：读行（按 `id` 对比、合并行级自定义字段）、事务内业务校验（目标存在 / 不重复 / 新选须启用）、应用到聚合与仓储、输出行值与 `detailDisplay` / `detailAttrs`、编辑校验用的 `PreviousRows`、表单 Schema 要带子表（`ObjectFormSchema`） | 约 300 行 + 内核「选择器子表」辅助约 150 行（省约 290 行净值） | **建议迁移，但先做内核辅助类**（不是给基类加 6 个子表钩子）：见 §2 |
| BOM `BomService`（1282） | Schema 记录 + 明细行 + 状态机 + 审批 + 版本 + 展开 / 反查 | 仅 `Create/Update/Delete/ToRecord` 约 310 行（24%） | 明细行含数量舍入、行号重排、循环引用检测、版本号、状态流转与审批回调；这些与 CRUD 的校验顺序、事务边界交织 | 省约 150–200 行，但要引入十余个钩子 | **不迁移**：收益小、耦合高，钩子会按 BOM 的需要塑形 |
| 工艺路线 `RoutingService`（1401） | 同 BOM，子表有两张（适用物料、工序行）+ 标准工时计算 | 同上约 25% | 同 BOM，另有「同一物料只能在一条生效路线」等规则 | 同上 | **不迁移**，理由同 BOM |
| 部门 / 计量单位 / 物料分类（306 / 248 / 264） | **不是** Schema 记录：类型化请求与响应 DTO（不经 `FormSubmission` / `SaveRecordRequest`）；部门、分类是树形 | 基类的契约（`RecordData`、表单 Schema 校验）与它们不同 | 要先把接口改成 Schema 记录（契约变更，前端页面也要重做） | — | **不适用**：不是重复，是另一种契约；是否改契约另议 |
| 用户（516） | 类型化 DTO；手机号、验证码、用户数上限、租户管理员保护 | 同上 | — | — | **不适用** |

## 2. 工序的方案：内核「选择器子表」辅助，而非给基类加子表钩子

`ProcessService` 的子表代码（`ReadRowsAsync` / `PrepareAsync` / `Apply` / `BuildRowsAsync` / `PreviousRows`，约 250 行）与「工序」几乎无关，只依赖契约 §4.4 的**选择器子表**形态：一列引用目标 + 行级自定义字段，行按 `id` 对比。它应成为内核里与 `DetailRows` 并列的 `PickerRows`，工序之外凡是「多选一类对象」的子表（以后的设备关联、角色成员等）都能用。

建议步骤：

1. 在内核抽出 `PickerRows<TRow>`：读行、`id` 对比应用、`detailDisplay` / `detailAttrs` 输出、`PreviousRows`；入参是行类型描述（子表键、目标列、行对象代码）和目标查询委托。
2. 基类加最小的子表接缝：`BuildSchemaAsync`（改用 `ObjectFormSchema` 带子表）、`ReadDetailsAsync` / `ApplyDetailsAsync` / `WriteDetails`（`RecordData.Detail*`），各一个虚方法，默认空。**先只服务工序**，等有第二个带子表的 Schema 记录需求再检验抽象是否合理（BOM / 路线不算：它们已判定不迁移）。
3. 回归：`ProcessApiTests`、`PermissionMatrixTests`、`TenantIsolation` 的工序用例、前端 `RecordFormDialog.spec`（已覆盖选择器子表）。

风险：基类只有一个子表消费者，接缝可能带上工序的特例。缓解办法是第 1 步先落地并让工序自用，第 2 步的接缝保持「虚方法 + 默认空」，不改变现有四个服务的行为。

## 3. 建议顺序与取舍

1. **物料**：加两个钩子（编码上下文、记录附加属性），迁移；约 0.5–1 人日，风险低，收益最大。
2. **工序**：先抽 `PickerRows`，再加基类子表接缝并迁移；约 1.5–2 人日，风险中等。
3. **BOM、工艺路线、部门、单位、分类、用户**：不迁移。BOM / 路线的重复主要在「读取 → 校验 → 保存」这条流水线的顺序与错误处理上，更适合在改它们的需求时随手整理，而不是为统一而统一。

## 4. 没有做的事 / 需要确认的前提

- 没有写原型，估算可能偏乐观；每步迁移之前先跑对应集成测试作基线，迁移后必须原样通过。
- 人天为粗估，未经计时。
- 物料已迁移（见 ADR 0084 #5）：只需要一个钩子（编码上下文），记录 attrs 钩子不需要；分类段在取号前由子类自行开读事务查询。
- 工序已迁移（见 ADR 0084 #6）：按 §2 先做内核 `PickerRows`，再加缺省空操作的子表接缝。接缝只有工序一个消费者，将来有第二个带子表的 Schema 记录时再检验抽象。

## 5. 已实施：BOM 迁移到 `RecordService`（BE-408 收尾）

§3 第 3 项原定「BOM 不迁移」，后来改变决定：内核的子表接缝（`ReadDetailsAsync` / `CheckDetailsAsync` / `ApplyDetails` / `PreviousDetailsAsync` / `WriteDetailsAsync`，工序已用）加上 `BeforeSaveAsync`（ADR 0087）足以承载 BOM 的整单保存，不需要再改内核。

- **迁移的部分**：`Get` / `Query` / `Create` / `Update` / `Delete` 与记录输出由基类承担（`BomService` 从 1282 行降到约 1030 行）。BOM 只声明差异：
  - 字段映射与版本号：新增未填时在事务内自动生成（`V1`、`V2`…），同一父项下不重复（`CheckReferencesAsync`，并发时由唯一索引兜底，`TranslateSaveFailure`）。
  - 明细行：`ReadDetailsAsync` 读行并合并自定义字段，`CheckDetailsAsync` 做父项类型、子项启用、用量按子项单位舍入、循环引用检测（原 `PrepareAsync`），舍入后的行暂存在草稿里交给 `ApplyDetails`；行号按提交顺序重排，`lines` 未提交视为未修改。
  - 只有草稿可改 / 可删：`CheckEditableAsync`（`basedata.bom.version_locked`）与 `CheckDeletableAsync`（`basedata.bom.not_deletable`）。
- **保留的部分**：提交审核、失效、新建版本、审批回调、多级展开、反查、状态动作查询仍是 `BomService` 自己的方法（状态机 + 审批 + 结构锁，不属于记录通用流程）。
- **接口与前端不变**：路由、请求 / 响应形态、错误码、权限都没改，不需要重新生成 API 客户端。
- **行为差异**：修改时版本号重复的并发兜底原先返回 `common.code_duplicated`，现在与新增一致，返回 `basedata.bom.version_duplicated`；版本号重复与明细校验的先后顺序有变（先查版本号，再做明细业务校验），同时出现两类错误时先报版本号重复。
- **工艺路线同样已迁移**：`RoutingService` 派生 `RecordService<Routing>`（1401 → 约 1150 行），做法与 BOM 相同，两张子表（适用物料、工序行）都走子表接缝，`CheckDetailsAsync` 里做适用物料 / 工序存在且启用、加工类型缺省、标准工时公式求值，`ApplyDetails` 新增时同时登记子表行、修改时按 `id` 对比。修改时同一版本链下版本号重复在 `CheckReferencesAsync` 里检查（新增是新版本链，不会重复，并发由唯一索引兜底）；提交 / 生效 / 失效 / 新建版本 / 版本列表 / 按物料取生效路线 / 审批回调保持自有方法。接口、错误码与前端不变。
- **至此带子表的服务都已迁移**；`BomService` / `RoutingService` 剩下的是各自的状态流转与结构查询。
