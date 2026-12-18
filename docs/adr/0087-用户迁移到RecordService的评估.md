# ADR 0087：用户是否迁移到 RecordService / Schema 记录的评估

- 状态：评估结论；§3 第 1 项已决定并实施（§6：新增 `multiReference`），用户本身的迁移**未实施**
- 日期：2026-12-18
- 关联：ADR 0026、0045（换绑手机号）、0084、0085、0086；PRD F-B09、F-A05 / F-A06、F-O03；`docs/contracts/schema-contract.md`

本评估基于阅读 `UserService`、`AppUser`、`UserRepository`、`UserEndpoints`、`UserContracts` 与内核 `RecordService` / `PickerRows`，**没有写原型**。

## 1. 结论

用户与已迁移的对象不同：**直接迁移会被迫修改 Schema 契约**，不适合当作与部门、分类同级别的机械迁移。建议先拍板 §3 的两个前置决定，再迁移。

## 2. 阻碍点

1. **所属部门是「多值引用」**：`AppUser` 通过无主键、无 `ext` 的关联表 `app_user_department` 保存多个部门。Schema 契约只有单值 `reference` 与「选择器子表」（`PickerRows`，行必须有 `id` 与 `ext`）。可选做法：
   - 新增字段类型 `multi_reference`（契约 CO-001 改动，前后端共同评审，涉及校验、列表筛选算子、导出、行范围 SQL）；
   - 或把关联表改成选择器子表（关联表加 `id`、`ext`，语义上给「用户-部门」行加自定义字段，意义不大）。
2. **平台层账号同步**：新增 / 启用 / 停用要在同一事务内调用 `ITenantUserAccountRegistry`（含失败补偿），启用还要名额锁与配额校验；`ProvisionTenantAdminAsync` 绕过配额。这些可以放进 `RecordService` 的钩子，但需要为「创建后、保存前后的外部副作用与补偿」增加接缝（现有 `TranslateSaveFailure` 只翻译异常）。
3. **手机号不可改且走专门换绑流程**：Schema 里要表达「创建可填、之后只读」的字段，并保留 `/phone-change-codes`、`/phone` 两个端点与前端对话框。
4. **数据范围**：需要 `UserRowScope : IListRowScope`（部门 ∩ 范围，或本人），可参照 `DepartmentRowScope`，但用户→部门是关联表，需先查 ID 集合。
5. **存量与测试面**：`is_enabled` 需改为 `status` 文本列（动态列表按同名列查询）并加 `ext`；`TenantAdminTests`、`DevAccountSeeder` 等原生 SQL、`UserApiTests` / `UserIsolationSpec` 等需改为记录体 `{values}`；前端 `UserListPage` / `UserFormDialog` 含名额条、部门树选择、换绑对话框，通用记录页不覆盖。

## 3. 前置决定（需产品 / 评审拍板）

1. 采用哪种多值引用方案（建议新增 `multi_reference` 字段类型，因为部门成员、设备责任人等后续对象也会用到）。
2. 用户页是否接受「通用记录页 + 页面级扩展点（名额条、换绑按钮）」，还是保留自有页面、只把后端迁移到 `RecordService`。

## 4. 收益与风险

- 收益：用户获得自定义字段、动态列表筛选 / 视图、导入导出（目前用户没有 `ext`）。
- 风险：登录链路相关（账号登记、租户管理员保护、名额并发）回归面大；数据迁移 SQL（`is_enabled → status`、加 `ext`）无迁移执行器，需手工执行。

## 5. 建议的实施顺序

1. 契约评审并实现 `multi_reference`（Schema 校验、列表算子、导出、前端控件）。
2. `RecordService` 增加「保存前后外部副作用 + 补偿」接缝。
3. 迁移 `UserService`、`UserRowScope`、列、端点；保留 `lookup` / `names` / `quota` / 换绑端点。
4. 前端页面改造与测试更新。

## 6. 已实施：多值引用字段类型 `multiReference`（契约 1.3）

§3 第 1 项选定「新增字段类型」。本次只做内核与契约，**不动用户**：

- **契约**：`multiReference`，值为不重复的 UUID 数组，必须带 `reference`；筛选运算符同 `multiSelect`（`contains` / `in` / `notIn` / `isEmpty` / `isNotEmpty`），不可排序；版本升到 1.3（后端常量、前端常量、样例同步；`schema-contract.md` 的类型表、校验表、运算符表已更新）。
- **范围**：只开放给**预置字段**。自定义字段暂不支持（`CustomSupported` 不含它；`FieldTypes` 只为 13 种类型保留库内取值 `multi_reference`）。预置字段在列表表里要有 `uuid[]` 列：列表查询用 `= ANY(列)`、`列 && @uuid[]`、`cardinality(列)`。
- **后端**：`SchemaChecker`、`FormValueValidator`（`validation.reference_invalid`）、`FilterOperatorMatrix`、`ListQuerySqlBuilder`、`ListSchemaFactory`、`AppModuleCatalog`（预置字段须声明引用配置）、`RecordValues.References` + `RecordInputKind.MultiReference`；列表显示名 `display[字段]` 是与值一一对应的名称数组（解析不到的项显示 ID），导出按「、」连接。
- **前端**：`@mes/shared` 的类型 / 矩阵 / 检查器 / 校验 / 筛选；表单新增 `SfMultiReferenceSelect`（远程搜索多选），只读时按标签显示；筛选输入按 `reference` 处理；字段类型显示名 `enum.kernel.field_type.multi_reference`。
- **未做**：导入（`multiReference` 列暂按文本解析，会得到 `validation.reference_invalid`；用户导入需要时再补）；引用存在 / 启用性校验仍由各服务的 `CheckReferencesAsync` 负责（内核 `ReferenceExistence` 只处理自定义字段）；没有任何对象使用该类型，所以没有端到端的 PostgreSQL 用例，列表 SQL 由单元测试断言。

用户迁移的 §3 第 2 项（页面扩展点）与 §5 的 2–4 步仍待办。
