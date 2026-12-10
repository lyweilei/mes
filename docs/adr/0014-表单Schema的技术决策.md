# ADR 0014：表单 Schema（MVP）与服务端校验的技术决策

- 状态：已采纳
- 日期：2026-12-10
- 关联：task.md BE-009（联调：FE-005）；PRD F-K02；`docs/contracts/schema-contract.md` §2、§4、§6.2、§8、§9；docs/standards/01 §4 §7、04 §6、05；ADR 0004、ADR 0009、ADR 0011、ADR 0013

按 CO-001 契约产出表单 Schema、并在保存时按同一份 Schema 做服务端校验时，对方案、契约与既有实现做了以下细化。

| # | 决策 | 原因 | 放弃的选项 |
| --- | --- | --- | --- |
| 1 | **接口 `GET /api/kernel/form-schemas/{objectCode}?mode=create\|edit\|view`**（操作名 `GetFormSchema`，响应 `FormSchema`），映射在 `Platform.Kernel.Metadata/FormSchemaEndpoints.cs`，由 `MapKernelMetadata` 挂到 `/api/kernel` 组下。`mode` 必填、区分大小写，缺省或取值不对返回 400 `common.request.invalid`；对象未登记返回 404 | 契约 §1 的路径；内核能力不属于任何模块（ADR 0004 #13）。`mode` 按查询串字符串接收再自行解析：框架的枚举绑定不区分大小写且接受数字，与契约的取值不一致 | `mode` 可省略并默认 `edit`；把 `mode` 声明为枚举参数交给框架绑定 |
| 2 | **Schema 由纯函数 `FormSchemaBuilder.Build(ObjectFieldSet, FormMode)`（`Platform.Kernel/Forms`）产出**，字段只来自 `IObjectFieldProvider`；接口与模块保存用例调用同一个函数 | 「后端产出唯一权威 Schema，前端渲染与后端校验共用同一份」（方案 §5）。纯函数可单测、可在模块用例中复用已读到的字段清单，不必再查一次库 | 只在接口里拼 Schema、保存时另写一套规则（两处会漂移）；为 Schema 单独建服务接口（MVP 只是字段清单的投影，不需要） |
| 3 | **MVP 只有一套默认表单、一个分组**：`formCode = {对象}.default`，表单与分组都是 2 列，分组代码 `basic`、标题资源键 `ui.kernel.schema_form.group.basic`（「基本信息」，在 `kernel.json`）；预置字段按声明顺序在前，自定义字段按创建顺序在后；不下发 `span`、`hidden`、`defaultValue`、`details` | task.md BE-009 只要求「按契约产出」；表单设计（分组、列数、隐藏、默认值）、按角色选表单（F-K02）与字段权限（F-K07）是后续任务，届时在 `FormSchemaBuilder` 中接入，接口与前端不变 | 现在就做表单设计器的数据结构；每个对象在代码里声明分组 |
| 4 | **只读规则**：`view` 下全部字段只读；`edit` 下声明为「创建后不可修改」的预置字段只读；计算字段永远只读。「创建后不可修改」用 `SystemFieldDefinition.Immutable` 声明（经 `ObjectField.Immutable` 传到 Schema），物料编码据此只读（ADR 0013 #6） | 不可修改是字段的固有属性，应由模块在声明字段时给出，而不是在 Schema 产出或保存用例里按字段键硬编码；`Immutable` 也进入预置字段指纹，修改后 `revision` 随之改变 | 在 `MaterialService` 里继续单独比较 `code`；新增 `ReadonlyModes` 之类的多值属性（MVP 只有这一种需求） |
| 5 | **值校验 `FormValueValidator`（`Platform.Kernel/Forms`）逐条照搬前端 `validateField` 的判定**，并以共用用例 `validation-cases.json` 全部通过为准（`Platform.Kernel.UnitTests/Forms`）。细节：「只含空白」按 ECMAScript `\s` 的字符集（比 `char.IsWhiteSpace` 多 U+FEFF、少 U+0085）；字数按 `EnumerateRunes` 计；整数接受数学上是整数的 JSON 数字（`1.0`、`1e2` 与 JS 一样算整数）且在 ±2^53−1 内；小数、日期、UUID 只认 ASCII 数字；最小 / 最大值用 `decimal` 精确比较；正则 `RegexOptions.ECMAScript`、超时 100 ms | PRD F-K02 要求页面校验与服务端结果一致，两端必须对同一输入给出同一错误；.NET 的 `\d`（非 ECMAScript 模式）、`$`、`char.IsWhiteSpace` 与 JS 的语义都不同，必须逐一对齐 | 用 DataAnnotations / FluentValidation（语义与契约不一致，也无法共用用例） |
| 6 | **正则整串匹配写作 `^(?:pattern)\z`**；超时按「格式不正确」拒绝，语法错误按放行（与前端一致，正则在字段定义保存时已校验过语法） | .NET 的 `$` 还能匹配末尾换行之前，JS 不能，`"CP-778\n"` 会被误放行；超时多半是恶意或病态输入，拒绝比放行安全 | 用 `$`；超时抛 500 |
| 7 | **保存校验 `FormSubmission.Validate(schema, values, previous)`**（纯函数，模块在新建 / 修改用例中调用，Schema 用 `create` / `edit` 模式产出），依次：① 不在 Schema 中的键（含已删除、其他租户的自定义字段；自定义字段写在顶层）、提交了计算字段的值 → `perm.field.readonly`；② 只读字段的值与修改前不同（JSON 深比较，`null` 与缺省相同）→ `perm.field.readonly`；③ 契约 §4.3 不做类型校验的类型形态不对（文本不是字符串、开关不是布尔、附件不是字符串数组、`ext` 不是对象）→ `common.request.invalid`；④ 规则校验 → 400 `common.validation.failed`，`errors[]` 按字段顺序、每个字段一条 | 前三类是请求本身有误或越权，逐字段报告没有意义；第 ④ 类与前端一致，便于前端把错误挂到控件上（契约 §8）。错误码全部复用已有的，没有新增 | 在每个模块里各写一遍；把越权也当作字段错误返回 |
| 8 | **修改时未提交的字段按修改前的值参与校验**，`null` 表示清空；停用选项按修改前的值放行 | 与 ADR 0013 #7「未提交不视为清空」一致；前端提交全部字段时两端结果相同，缺省只会来自将来的字段权限隐藏，那时更不应因隐藏字段未提交而误报必填 | 只校验提交了的字段（必填的自定义字段可以靠不提交绕过） |
| 9 | **整数字段提交字符串等「契约 §4.3 有类型校验」的情形改为字段错误**（如 `validation.integer`），不再是 BE-012 的 400 `common.request.invalid`；`ExtensionValues` 的形态检查保留作为合并前的兜底，整数改为接受数学上是整数的值并以整数字面量存库 | 与前端 `validateField` 一致（用例「整数：字符串不是整数」）；兜底检查保证无论调用方是否先校验，库中值的类型都与字段类型一致（ADR 0009 #6） | 保留 BE-012 的 `common.request.invalid`（与共用用例不一致） |
| 10 | **物料用例改为调用内核校验**：`MaterialService` 去掉自己的未知字段检查与编码只读比较，改为 `FormSubmission.Validate`；领域对象 `Material` 的必填 / 字数检查保留 | 规则只在一处声明（`SystemFields` + 自定义字段定义），模块不自建（「内核能力由内核提供」）；领域检查是非 HTTP 路径的最后防线（ADR 0013 #5） | 删掉领域检查 |
| 11 | **引用记录有效性（`common.record.disabled` / `validation.reference_invalid`）、编码唯一等只有服务端能判定的规则不在 `FormSubmission` 中**，由各模块用例在校验之后判定 | 需要查询被引用对象或本模块的表，内核不能跨模块读；当前物料没有引用字段 | 由内核按 `reference.objectCode` 查库（跨模块读，违反模块边界） |
| 12 | **跨租户回归**：`FormSchemaIsolationSpec`（`NotListed`）断言本租户新建的自定义字段名称不出现在其他租户的表单 Schema 中 | 表单 Schema 含租户的自定义字段定义，是租户数据 | 标记为豁免（Schema 并非与租户无关） |
