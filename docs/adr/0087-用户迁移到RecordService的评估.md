# ADR 0087：用户是否迁移到 RecordService / Schema 记录的评估

- 状态：评估结论；**未实施**，需先完成 §3 的前置决定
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
