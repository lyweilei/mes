# ADR 0021：Schema 渲染器与真实接口联调的技术决策

- 状态：已采纳
- 日期：2026-12-11
- 关联：task.md FE-005（联调 BE-009）、FE-006（联调 BE-010）；BE-005、BE-011、BE-012、BE-014；`docs/contracts/schema-contract.md` §2、§6、§7；docs/standards/04 §3、07 §5、07 §10；ADR 0010、0011、0012、0017

FE-005 / FE-006 先用契约样例开发（ADR 0011、0012），本次接到真实接口：浏览器 → Vite → 网关 → 宿主，物料的列表 Schema、查询、导出、表单 Schema、读取、新增、修改、删除全链路跑通。下列决策多数来自联调中发现的问题。

| # | 决策 | 原因 | 放弃的选项 |
| --- | --- | --- | --- |
| 1 | **联调页为开发页 `basedata.dev.material`（`/dev/basedata/material`）**：SfTable 接物料查询 / 导出，工具栏「新增」、行操作「编辑 / 删除」打开 `MaterialFormDialog`（SfForm + 表单 Schema `create` / `edit`） | 正式的物料页面属于 FE-110（依赖 FE-108 表单设计），联调只需要证明渲染器与接口契约一致；开发页只在开发环境登记（ADR 0011 #9），生产构建不包含 | 直接实现 FE-110 物料页（越过依赖）；只在 kernel 样例页里切换数据源（样例页还要保留离线演示） |
| 2 | **网关只从 `Authorization` 头取令牌**（`UseAspNetCore().DisableAccessTokenExtractionFromBodyForm()`） | OpenIddict 校验端默认还读取 form 请求体里的 `access_token`；网关的 `UseAuthentication` 对每个请求执行，读过的请求体不可再读，YARP 转发出去的是空体——登录接口 `/api/auth/token` 正是 form 请求，经网关登录必然失败（宿主记 499、前端收到 400）。网关集成测试此前只发 JSON 体，没有覆盖；新增回归用例 `TokenRequest_FormBody_IsForwardedIntact`（桩记录请求体） | 网关启用请求体缓冲（`EnableBuffering`，每个请求多一次内存 / 磁盘拷贝）；把 `/api/auth/**` 排除出认证中间件（打散认证管线，且其他 form 请求仍会被吞） |
| 3 | **`JsonElement` 在客户端定义为 JSON 值联合类型**：`nswag.json` 的 `excludedTypeNames` 排除它，再由 `extensionCode`（`packages/api-client/nswag/extension.ts`）原样插入 `type JsonElement = string \| number \| boolean \| null \| JsonElement[] \| { [key: string]: JsonElement }` | 后端的筛选值、字段默认值是 `JsonElement`，OpenAPI 中为空 Schema `{}`（任意值），NSwag 却把具名的空 Schema 生成为对象接口，字符串、数字、数组都赋不进去，页面只能整体强转；改在生成器配置里修正后，请求类型与 `@mes/shared` 直接兼容，重新生成仍可复现（CI 的一致性检查不受影响） | 后端把 `JsonElement` 内联为匿名 Schema（要改 OpenAPI 文档管线，且影响所有引用处的文档可读性）；生成后手改 client.ts（下次生成即丢失） |
| 4 | **Schema 类型的收窄只在 `platform/api/schemas.ts` 做一次**：`fetchFormSchema` / `fetchListSchema` 把生成类型转为 `@mes/shared` 的契约类型 | 两边同源于后端 C# 契约，唯一差别是契约把 `formula.resultType` 收窄为可作结果的类型（契约 §3.4），后端类型写的是全部字段类型；收窄集中在一处，运行时由渲染器在开发环境下的 `checkFormSchema` / `checkListSchema` 把关（真实接口的 Schema 联调时零告警）。查询 / 导出 / 保存请求与记录无需转换 | 每个页面各自 `as` 强转；为 `@mes/shared` 再写一套运行时转换（结构一致，纯属开销） |
| 5 | **`null` 一律等同省略**：`createFormValues` 只在 `defaultValue` 既非 `undefined` 也非 `null` 时填入默认值 | 后端对所有缺省的可选属性输出 `null`（契约 §2 允许：空值字段可省略、等同 `null`，前端不得依赖两者区别）；原实现只判 `undefined`，新建时会把每个字段都填成 `null` 并提交。其余渲染器代码已按 `== null` 处理 | 后端改为省略 `null`（契约明确两者等价，前端仍须容忍） |
| 6 | **接口失败统一经 `platform/api/errors.ts` 提示**：`errorText` 取 ProblemDetails 的 `messageKey` 与参数（附追踪号），`TypeError` 提示网络异常，其余提示稍后再试；SfTable 的查询、导出失败由表格自己捕获并以消息条提示（查询失败保留当前行，过期请求的失败不提示） | 生成的客户端把错误响应原样抛出；表格内部以 `void load()` 触发查询，不捕获就成了未处理的 Promise 拒绝、用户看不到任何反馈。与登录页（ADR 0019）同一套文案规则，前端只按错误码分支（04 §3） | 由页面在 `query` 函数里捕获（每个页面重复，且吞掉错误后表格无法区分失败与空结果） |
| 7 | **保存失败的处理**：400 的字段级错误 `errors[]` 交给 `SfForm.setErrors` 标红，同时消息条提示；409 `common.concurrency.conflict` 弹确认框，确认后重新加载记录（放弃本地修改）再由用户重新保存；其余错误只提示，对话框保持打开 | 契约 §6 的保存语义：修改必须带 `version`，冲突时不能静默覆盖他人修改（BE-014）；重新加载后版本号随之更新 | 冲突时自动用新版本号重试（会覆盖他人修改）；冲突后直接关闭对话框（丢失用户输入且无说明） |
| 8 | **同步导出由 `saveFile` 交给浏览器下载**：文件名取响应的 `Content-Disposition`（生成的客户端已按 RFC 5987 解析 `filename*`），对象 URL 延后 60 秒释放 | 浏览器在点击后才异步读取 blob，立即释放会让下载丢失文件名甚至失败。注意：无头 Chromium 会把非 ASCII 的 `download` 文件名替换为 `download`（ASCII 文件名正常），属于测试环境的限制，桌面浏览器正常 | 导出改为 GET 链接直接下载（需要把令牌放进 URL）；文件名由前端拼（与后端的命名规则重复） |
| 9 | **注册 vxe-pc-ui 的 `VxeLoading`、`VxeTooltip`**（按需引入组件与样式） | vxe-table 4.x 的加载遮罩与 `show-overflow` 的溢出提示依赖这两个组件，缺失时控制台报错、加载状态不显示；此前组件测试与样例页没有暴露这一点 | 引入整个 vxe-pc-ui（体积大）；关掉 `loading` 与 `show-overflow` |

## 联调中确认无需改动的点

- 列表 Schema、表单 Schema、记录、查询响应与契约样例结构一致（除 #3、#5），自定义字段（选项、小数位、日期、开关）的渲染、筛选、排序、导出表头与显示文本均正确
- 编码重复返回 422 `common.code.duplicated`，没有字段级 `errors[]`，前端以消息条提示；如需在编码字段上标红，由后端在该错误中附字段路径（后续在 BE-115 物料完善时考虑）
- 后台最小适配宽度 1366px（07 §150）：低于该宽度出现整页横向滚动属预期；列多时由 vxe-table 在表格内横向滚动
