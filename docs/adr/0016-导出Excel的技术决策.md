# ADR 0016：导出 Excel（MVP）的技术决策

- 状态：已采纳
- 日期：2026-12-10
- 关联：task.md BE-011（依赖 BE-010，联调 FE-006）；PRD F-K03、F-K09；`docs/contracts/schema-contract.md` §3.3、§5、§6.1、§7.5；docs/standards/04 §5、05 §1 §4；ADR 0007、ADR 0012 #8

BE-011 的依赖 BE-010（动态列表：列表 Schema、Dapper 查询、筛选白名单）尚未实现。本任务先把导出管线做完整，只留一个「按条件读行」的接口给 BE-010 实现；对方案、规范与契约做了以下细化或偏离。

| # | 决策 | 原因 | 放弃的选项 |
| --- | --- | --- | --- |
| 1 | **新增项目 `Platform.Kernel.ImportExport`**（导出现在、导入 BE-303 以后），Excel 读写用 **MiniExcel 2.0.1，只引用 `MiniExcel.OpenXml`**（Apache-2.0，net10.0 下无第三方依赖，漏洞扫描无告警） | task.md 指定 MiniExcel；流式写出、内存占用小，适合导入导出的大数据量；2.x 拆包后可以不带 CSV 部分。导入与导出共用表头命名与值格式（#3、#4），放在同一项目 | ClosedXML（DOM 模型，大文件内存高）、EPPlus（5.x 起商业许可）、NPOI（体积大、API 繁琐）；MiniExcel 1.x（只剩维护分支） |
| 2 | **行数据源抽象放在 `Platform.Kernel.Lists`**：`IListSchemaProvider.GetAsync(objectCode)` 给出当前用户的列表 Schema；`IListRowSource.ReadAsync(ListRowQuery)` 按「筛选 + 排序 + 导出列 + 行数上限」返回 `IAsyncEnumerable<RecordData>`。两者都由 BE-010 实现；导出只依赖接口 | 行的结构直接用契约 §6.1 的 `RecordData`（`values` 按键路径、引用 / 附件的显示文本在 `display`），与 `POST …/query` 的行完全相同，BE-010 只需写一套行映射；异步导出（BE-301）以后复用同一个数据源 | 导出自己拼 SQL（违反「查询走 Dapper 手写 SQL 由列表内核统一实现」，筛选白名单会有两份）；扁平 `字典<键, 值>`（引用显示文本无处安放，要再定义一套结构） |
| 3 | **请求先由 `SchemaChecker.CheckExport` 按 Schema 检查**（筛选字段白名单、运算符、值的形式与类型、可排序、导出列存在 / 可导出 / 不重复），不通过返回 400 `common.request.invalid`，`detail` 列出问题。数据源收到的条件都已合法 | 契约 §7.1 的白名单规则与列表查询共用同一个检查器（CO-001 已实现），导出与查询的判定不会分叉；BE-010 的 `…/query` 也应调用 `CheckListQuery` | 由数据源自行校验（每个实现都要重复一遍） |
| 4 | **`export.enabled = false` 返回 403 `perm.function.denied`**；业务对象未登记或对当前用户不可见返回 404；`columns` 为空数组返回 400；省略 `columns` 取 Schema 默认列中可导出的字段（不可导出的静默跳过），省略 `sort` 取 `defaultSort` | `export.enabled` 就是导出权限（契约 §7.5「无导出权限……后端返回 403」），沿用已有的权限错误码，前端无需新分支；默认列是 Schema 给的，用户没有点名要附件这类不可导出的列 | 新增 `kernel.export.disabled`（与 `perm.function.denied` 语义重复） |
| 5 | **超过 `export.syncMaxRows` 时返回 422 `kernel.export.too_many_rows`（参数 `max`）**，提示缩小筛选范围；不返回契约中的 202。数据源以 `Limit = syncMaxRows + 1` 读取，读到第 `syncMaxRows + 1` 行即停止并报错，不另查总数 | 任务中心（BE-301）在 M3 才有，现在返回 202 `taskId` 无处可查；读多一行即可判断是否超限，省一次 COUNT。BE-301 上线后改为 202（契约不变，前端 SfTable 已支持，ADR 0012 #8），本错误码届时保留给「超过异步导出上限」或标注废弃 | 超限也同步生成（大文件拖垮请求线程与内存）；只导出前 `syncMaxRows` 行（用户以为导全了） |
| 6 | **先读完（至多 `syncMaxRows` 行）再在内存中生成 xlsx，最后一次写回响应**（`Results.File`，200，`Content-Disposition: attachment` 带 `filename*=UTF-8''…`） | 超限必须在写出响应体之前判定，状态码才能是 422；同步导出的行数有上限，内存可控；文件生成完再写回，避免 MiniExcel 在响应流上产生同步 IO | 直接流式写响应（出错时响应已开始，只能断开连接） |
| 7 | **单元格一律写为文本**：小数按字段 `scale`（省略为 6）补零 / 去掉多余的末尾 0，**不舍入**（舍入只能由内核在写入时完成，方案 §5.1）；整数按十进制文本；日期 `yyyy-MM-dd`；日期时间换算到 `ImportExport:TimeZone`（默认 `Asia/Shanghai`）后写 `yyyy-MM-dd HH:mm:ss`；单选写选项显示名，多选、附件文件名用「、」连接；开关写 `common.value.yes` / `common.value.no`；引用写 `display` 中的显示名；选项值不在选项中、引用缺显示文本时原样输出原值 | `numeric(18,6)` 最多 18 位有效数字，Excel 双精度只有 15 位，写成数字会悄悄丢精度；与契约「数值按字符串传输」一致，导入（BE-303）读回同样的文本；与前端只读展示（`field-text.ts`）的取值规则一致。文本单元格不会被 Excel 当公式执行，`=…` 开头的租户数据不构成公式注入。租户时区尚未建模，先用平台统一时区（与短信日限额同一时区） | 数值写成 Excel 数字（可直接求和，但大数与小数精度丢失）；日期写成 Excel 日期（时区与格式要另行约定，导入时还要反解） |
| 8 | **表头与枚举文案取自前端资源文件**：`Platform.Kernel.Web` 新增 `LocaleResources`，加载嵌入的 `locales/zh-CN/*.json` 全部键（`ErrorMessageCatalog` 改为复用同一个加载器）；显示名按契约 §3.3 取「`label` 非空用 `label`，否则资源键文案」，都没有时退回字段键 | 规范 05 §1 要求导出列名走资源键；`field.*` / `enum.*` 已由前端定义，后端再存一份（05 §4 写的 `src/<项目>/Resources/zh-CN.json`）必然漂移，与 ADR 0007 对 `error.*` 的处理同理。**这是对 05 §4 的偏离**：凡是与前端共用的键都以前端文件为准，后端专有文案（通知模板等）才另存 | 后端维护一份 `Resources/zh-CN.json` |
| 9 | **文件名 `{对象显示名}_{yyyyMMddHHmmss}.xlsx`**，对象显示名取资源键 `ui.{对象代码}.title`（规范 05 §2 的示例键），没有时退回对象代码；工作表名同显示名（去掉 Excel 不允许的字符、截断到 31 字）；首行表头冻结；列宽取列表 Schema 默认列的像素宽度 ÷ 7 | 用户下载多次时能区分；对象名称是用户可见文案，必须走资源键 | 固定文件名 `export.xlsx`；文件名带对象代码（用户看不懂） |
| 10 | **接口约定 `MapListExport(pattern, objectCode)`**：模块在自己的路由组里一行接入 `POST /api/{模块}/{资源}/export`，另补 `.WithName` / `.WithSummary`；OpenAPI 的 200 响应描述为内联 `type: string, format: binary`，NSwag 生成的客户端方法返回 `FileResponse`，页面以 `exportData` 传给 SfTable（ADR 0012 #2） | 每个可导出对象的导出接口除对象代码外完全相同，集中在内核保证行为一致 | 每个模块手写导出端点 |
| 11 | **本任务不注册任何导出接口，宿主也不调用 `AddKernelListExport`** | 没有 BE-010 的 `IListSchemaProvider` / `IListRowSource` 实现，接口无法工作（开发环境启动时的依赖校验还会失败）；半成品接口还要进 OpenAPI、生成客户端、登记跨租户用例。BE-010 落地时一并：宿主调用 `AddKernelListExport`、物料加一行 `MapListExport`、补 `ui.basedata.material.title` 文案、跨租户用例（`NotListed`）、重新生成 API 客户端 | 先注册物料导出接口、数据源用临时实现（会被 BE-010 推翻） |
| 12 | **测试**（`tests/Platform.Kernel.ImportExport.UnitTests`）用契约样例 `material.list.json`、`material.export-request.json`、`material.query-response.json`：请求校验、表头命名、逐类型的值格式、写出再用 MiniExcel 读回、同步上限（恰好等于 / 超过）、文件响应头与错误响应、OpenAPI 描述 | 与前端共用样例，联调前两端对「导出什么」的理解已对齐 | 等 BE-010 完成后只做集成测试 |

## 补充：接入动态列表（BE-010 合入后）

#11 所述的接入已完成：`DynamicListService` 同时实现 `IListSchemaProvider`（即 `GetSchemaAsync`，失败返回 `null` → 404）与 `IListRowSource`（`ListQuerySqlBuilder.BuildRows`：条件与排序与列表查询共用，不分页，`LIMIT syncMaxRows + 1`）；行在对象所属模块的租户事务内一次读完再逐行返回，事务不跨越调用方的枚举——同步导出行数有上限，内存可控，异步导出（BE-301）需要时再改为事务内流式读取。宿主调用 `AddKernelListExport`；物料接口 `POST /api/basedata/materials/export`（`ExportMaterials`）；跨租户用例为 `Custom`（xlsx 是压缩包，标记不会以明文出现在响应中，读回工作表比对）。导出与列表查询都以 `.WithoutIdempotency` 豁免幂等（ADR 0018）。
