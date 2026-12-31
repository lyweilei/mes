# Schema 契约（表单 / 列表）

- 契约版本：**1.4**（1.4 新增字段类型 `money`（金额，值同 `decimal`，语义是金额，打印可选中文大写）与 `image`（图片，值同 `attachment`，只允许图片类文件），见 ADR 0098；1.3 新增字段类型 `multiReference`（多值引用，只开放给预置字段），见 ADR 0087；1.1 新增明细子表、行内带出与数量即时舍入，见 CO-002 / ADR 0057；1.2 新增子表选择器 `layout` / `pickerColumn`，见 CO-003 / ADR 0064。两端类型、检查器、样例已随 CO-003 落地）
- 对应任务：task.md CO-001、CO-002、CO-003；需求 PRD F-K01（自定义字段）、F-K02（动态表单）、F-K03（列表、筛选与视图）、F-K09（导出）
- 实现：后端 `src/Platform.Kernel/Schemas/`，前端 `web/packages/shared/src/schema/`
- 样例：`docs/contracts/samples/`（前端模拟数据与前后端契约测试共用，见第 9 节）
- 决策记录：`docs/adr/0004-schema-契约的技术决策.md`、`docs/adr/0057-明细子表契约的技术决策.md`、`docs/adr/0064-多选引用与候选查询契约的技术决策.md`

**变更纪律**：本契约是前后端共同的接口。任何修改（含样例）都须**前端与后端负责人共同评审**；修改时同步改两端类型、两端检查器与样例，并按第 2 节规则调整版本号。

---

## 1. 总览

方案 §5「动态表单」的要求是：**后端产出唯一权威 Schema，前端渲染与后端校验共用同一份**。本契约定义这份 Schema 及与之配套的数据载荷：

| 载荷 | 方向 | 用途 | 接口（BE-009 / BE-010 实现） |
| --- | --- | --- | --- |
| 表单 Schema `FormSchema` | 后端 → 前端 | 渲染新建 / 编辑 / 查看页；后端保存时按它校验 | `GET /api/kernel/form-schemas/{objectCode}?mode=create\|edit\|view` |
| 列表 Schema `ListSchema` | 后端 → 前端 | 渲染列表的列、筛选条件、排序、分页、导出 | `GET /api/kernel/list-schemas/{objectCode}` |
| 记录数据 `RecordData` | 后端 → 前端 | 表单回显、列表行 | `GET /api/{模块}/{资源}/{id}` |
| 保存请求 `SaveRecordRequest` | 前端 → 后端 | 新建 / 修改 | `POST /api/{模块}/{资源}`、`PUT /api/{模块}/{资源}/{id}` |
| 列表查询 `ListQueryRequest` / `ListQueryResponse` | 双向 | 筛选、排序、分页 | `POST /api/{模块}/{资源}/query` |
| 导出 `ExportRequest` | 前端 → 后端 | 导出当前筛选结果 | `POST /api/{模块}/{资源}/export` |

- `objectCode` 是业务对象代码（`IAppModule.BusinessObjects` 中声明，如 `basedata.material`），接口路径中原样使用
- Schema 是**按当前用户解析后的结果**：后端已按角色选定表单（F-K02「一个对象多套表单按角色分配」）、已应用字段权限（F-K07）、已合并租户对预置字段的改名与自定义字段。前端不做任何权限判断（07 规范 §6）
- 所有 JSON 字段 camelCase；枚举值为字符串；空值字段可以省略（等同 `null`），前端不得依赖「字段存在但为 null」与「字段省略」的区别

---

## 2. 版本

每份 Schema 都带两个版本标识：

| 字段 | 含义 | 何时变化 |
| --- | --- | --- |
| `schemaVersion` | 契约格式版本，`主.次`，当前 `"1.4"` | 契约本身修改时 |
| `revision` | 元数据修订号，不透明字符串 | 租户改了字段、表单、列表配置，或用户角色变化时 |

**`schemaVersion` 规则**

- **次版本**：只做向后兼容的新增（新增可选属性、新增字段类型、新增运算符、新增枚举值）。旧前端遇到不认识的属性忽略；遇到不认识的字段类型，按只读文本展示该字段的值并在控制台告警；遇到不认识的运算符，不在筛选面板中提供
- **主版本**：删除或改名属性、改变语义、改变值的表示方式。前端只接受自己支持的主版本，主版本不同时拒绝渲染并提示刷新页面（新前端版本随后端一起发布）
- 后端只产出当前版本；前端用 `isSupportedSchemaVersion()` 判断

**`revision` 规则**：前端可以按 `objectCode + mode + revision` 缓存 Schema。字段变更「即时生效，无需重新登录」（F-K01 规则 4）由此实现：接口每次都返回最新 `revision`，前端发现与缓存不同即替换。

---

## 3. 字段

表单与列表共用同一套字段描述（`FieldBase`），各自再加上自己的属性。

### 3.1 字段类型

| `type` | 名称（F-K01） | 值的 JSON 表示 | 说明 |
| --- | --- | --- | --- |
| `text` | 单行文本 | `string` | |
| `textarea` | 多行文本 | `string` | |
| `integer` | 整数 | `number` | 取值范围限定在 ±9007199254740991（JS 安全整数），后端用 `long` |
| `decimal` | 小数 | `string`，如 `"12.500000"` | 01 规范 §6：数值按字符串传输；前端用 decimal 工具计算，不用浮点 |
| `date` | 日期 | `string`，`YYYY-MM-DD` | |
| `datetime` | 日期时间 | `string`，ISO 8601 带偏移，如 `2026-12-09T08:30:00+08:00` | 展示按租户时区 |
| `select` | 单选 | `string`（选项值） | 必须带 `options` |
| `multiSelect` | 多选 | `string[]`（选项值，不重复） | 必须带 `options`；空选为 `[]` 或 `null` |
| `switch` | 开关 | `boolean` | |
| `reference` | 引用业务对象 | `string`（被引用记录的 UUID） | 必须带 `reference`；显示文本见第 6 节 `display` |
| `multiReference` | 多值引用业务对象 | `string[]`（被引用记录的 UUID，不重复） | 1.3。必须带 `reference`；只开放给预置字段（自定义字段暂不支持）；显示文本为 `display` 里与值一一对应的 `string[]`；预置字段在列表表里对应 `uuid[]` 列 |
| `attachment` | 附件 | `string[]`（附件 UUID） | 可带 `attachment`；文件名见 `display` |
| `money` | 金额 | `string`，同 `decimal` | 1.4。存储、校验、`scale` / `rules.min` / `rules.max`、筛选运算符都与 `decimal` 一致；不支持 `quantity`（数量舍入只给 `decimal`）；打印可选「中文大写」 |
| `image` | 图片 | `string[]`（附件 UUID），同 `attachment` | 1.4。可带 `attachment`（文件数、大小；`accept` 只能是图片扩展名 `.png` / `.jpg` / `.jpeg` / `.webp` / `.svg`）；保存时服务端按扩展名核对，非图片文件报 `validation.attachment_type`；文件名见 `display` |
| `formula` | 计算字段 | 与 `formula.resultType` 对应类型一致 | **永远只读**，只在服务端求值（F-K06）；保存时前端不提交，提交了也忽略 |

`null` 表示「无值」。

> 字段类型创建后不可变更（F-K01 规则 2），因此同一 `key` 的 `type` 在任何 `revision` 下都相同，前端可以放心按 `key` 缓存列宽等个人设置。

### 3.2 字段键 `key` 与预置 / 自定义字段

| `source` | 含义 | `key` 格式 | 示例 |
| --- | --- | --- | --- |
| `system` | 预置字段（代码中定义的列） | camelCase：`^[a-z][a-zA-Z0-9]*$` | `code`、`categoryId` |
| `custom` | 自定义字段（存于 `ext jsonb`） | `ext.` + 字段编码，编码为 `^[a-z][a-z0-9_]{0,39}$` | `ext.customer_part_no` |

- `key` 同时是**值路径**：`ext.customer_part_no` 的值在记录数据里位于 `values.ext.customer_part_no`（嵌套对象），在筛选、排序、错误、`display` 里直接写完整路径 `"ext.customer_part_no"`
- 自定义字段编码创建后不可修改（F-K01），所以 `key` 是稳定的

### 3.3 显示文本：资源键与文本

预置字段的名称是资源键，自定义字段的名称是租户录入的文本（05 规范 §1）。凡是用户可见的名称都成对出现：

| 属性对 | 用途 |
| --- | --- |
| `labelKey` / `label` | 字段名称 |
| `helpKey` / `help` | 帮助提示（F-K01「帮助提示」） |
| `titleKey` / `title` | 分组、明细子表标题 |
| `option.labelKey` / `option.label` | 选项名称 |

**取值规则**（两端一致）：`label` 非空时直接显示 `label`（租户改名覆盖值、自定义字段名称）；否则显示 `t(labelKey)`。两者至少有一个。

### 3.4 公共属性 `FieldBase`

| 属性 | 类型 | 必有 | 说明 |
| --- | --- | --- | --- |
| `key` | string | 是 | 见 3.2 |
| `type` | FieldType | 是 | 见 3.1 |
| `source` | `system` \| `custom` | 是 | |
| `labelKey` / `label` | string | 至少其一 | 见 3.3 |
| `helpKey` / `help` | string | 否 | |
| `options` | FieldOption[] | `select`、`multiSelect` 必有 | 见下 |
| `reference` | ReferenceOptions | `reference`、`multiReference` 必有 | 见下 |
| `attachment` | AttachmentOptions | 否 | 仅 `attachment` |
| `formula` | FormulaOptions | `formula` 必有 | 见下 |
| `scale` | integer 0–6 | 否 | 仅 `decimal` / `money`（及 `formula` 结果为 `decimal`）：小数位数，用于输入校验与显示。省略时按 6 位。带 `quantity` 的数量字段取 6（输入上限），按单位的舍入见 3.5 |
| `quantity` | QuantityOptions | 否 | 仅 `decimal`：数量字段按计量单位即时舍入，见 3.5 |

`FieldOption`：

| 属性 | 类型 | 说明 |
| --- | --- | --- |
| `value` | string | 选项值。预置枚举为小写下划线（如 `self_made`）；自定义选项为租户定义的编码 |
| `labelKey` / `label` | string | 至少其一；预置枚举用 `enum.*` 资源键 |
| `disabled` | boolean | 已停用的选项：已有数据照常显示，新录入时不可选 |

`ReferenceOptions`：

| 属性 | 类型 | 说明 |
| --- | --- | --- |
| `objectCode` | string | 被引用的业务对象，如 `basedata.uom` |
| `lookupUrl` | string | 候选项查询接口（`GET`，参数 `keyword`、`page`、`pageSize`，返回 `{ items: [{ id, label, attrs? }], total, page, pageSize }`）。由后端给出，前端不拼路径 |
| `fill` | `{ [目标字段路径]: 属性名 }` | 选定候选项后带出的值（1.1）：把候选项 `attrs` 中的属性写入目标字段，见 3.5 |
| `params` | `{ [查询参数名]: 字段路径 }` | 请求候选项时附带的参数（1.1）：取字段当前值作为查询参数，见 3.5 |

前端用 `packages/api-client` 的通用 `lookup` 方法调用 `lookupUrl`（只接受同源 `/api/` 相对路径的 `GET`，规范 07 §5、ADR 0064 #7），不逐个映射到生成的客户端方法。

候选接口只返回启用的记录（PRD 基础资料通用规则「停用后不能在新单据中被选择」）。候选项的 `attrs` 是被引用记录的附加属性（对象，键为 camelCase 属性名），只在本字段或其他字段用到时（`fill`、`quantity.unitFrom`）才需要返回。

`AttachmentOptions`：`maxCount`（最多文件数）、`accept`（允许的扩展名，如 `[".pdf", ".dwg"]`）、`maxSizeMb`（单个文件上限）。都可省略，省略时用内核默认值（文件数 20，类型与大小随附件对象的配置）。字段上的 `accept` / `maxSizeMb` 只能在附件对象的配置之内收窄（上传时按对象校验，保存单据时按字段校验，字段错误 `validation.attachment_type` / `validation.attachment_size`、超过 `maxCount` 为 `validation.max`）。

`FormulaOptions`：`resultType`，取值 `text` / `integer` / `decimal` / `date` / `datetime` / `switch`。表达式本身不下发给前端。

### 3.5 字段路径、行内带出与数量舍入（1.1）

**字段路径**：`fill` 的目标、`params` 与 `quantity.unitFrom` 的来源都用字段路径指向表单中的另一个字段。

| 写法 | 指向 | 可用位置 |
| --- | --- | --- |
| `parentMaterialId` | 表头字段 | 表头字段、子表列 |
| `row.processingType` | 同一行的列 | 只能用于子表列 |

路径必须指向本表单中存在的字段；属性名与查询参数名为 camelCase（`^[a-z][a-zA-Z0-9]*$`）。

**`fill` 带出**：用户选定候选项后，前端对 `fill` 中的每个目标字段，若其值为空或**尚未被用户手动修改**，就写入候选项 `attrs[属性名]`；候选项没有该属性时不改动。目标字段不能是计算字段，也不能是自身。服务端保存时，对仍为空的目标字段按同一规则补齐，保证不经前端也一致。

**`params` 依赖**：前端请求候选项时，把每个来源字段的当前值作为查询参数附上（值为数组时重复同名参数）。任一来源为空时不发请求、候选项为空。来源变化后，已选的值不自动清空，保存时由服务端校验约束（不能只靠前端过滤）。

**数量舍入 `QuantityOptions`**（仅 `decimal`；两种写法二选一）：

| 写法 | 含义 |
| --- | --- |
| `{ "scale": 2, "roundingRule": "half_up" }` | 固定单位：按给定的精度位数（0–6）与取舍规则舍入 |
| `{ "unitFrom": "row.childMaterialId" }` | 随所选记录的单位：来源必须是 `reference` 字段，其候选项与记录数据的 `attrs` 中提供 `scale`（0–6）与 `roundingRule` |

取舍规则 `roundingRule` 为 `half_up`（四舍五入，恰在中间时远离零）/ `up`（向上保留，远离零）/ `down`（向下保留，趋向零），与计量单位（PRD F-B01）一致。

- **前端即时舍入**：值提交编辑（失焦、回车、粘贴后）与单位来源变化时，前端按单位舍入并写回字段，用户立即看到结果；单位来源为空或缺少属性时不舍入，只按 `scale` 校验。舍入用 `packages/shared` 的 `roundQuantity`
- **服务端为准**：保存时服务端用内核 `QuantityRounding` 再舍入一次后落库，并回显舍入后的值（方案 §5.1：只有内核舍入会落库）
- **两端一致**：`samples/rounding-cases.json` 给出「值、位数、规则 → 结果」，前端 `roundQuantity` 与后端 `QuantityRounding.Round(string, …)` 的测试都必须逐条通过。结果为去掉多余尾零的十进制字符串，负零写作 `"0"`

---

## 4. 表单 Schema `FormSchema`

```jsonc
{
  "schemaVersion": "1.1",
  "objectCode": "basedata.material",
  "formCode": "basedata.material.default",   // 按角色选定的那一套表单
  "mode": "edit",                             // create | edit | view
  "revision": "r-20261210-0001",
  "columns": 2,                               // 分组未指定列数时的默认值
  "fields": [ /* FormFieldSchema[]，顺序无意义，布局看 groups */ ],
  "groups": [
    { "code": "basic", "titleKey": "ui.basedata.material.group.basic", "columns": 2,
      "fields": ["code", "name", "spec", "categoryId"] }
  ],
  "details": [ /* 明细子表，见 4.4 */ ]
}
```

### 4.1 表单字段 `FormFieldSchema`

在 `FieldBase` 之上增加：

| 属性 | 类型 | 默认 | 说明 |
| --- | --- | --- | --- |
| `required` | boolean | false | 必填 |
| `readonly` | boolean | false | 只读：显示但不可编辑。`mode = view` 时后端把所有字段都置为只读 |
| `autoGenerated` | boolean | false | 由系统生成：`mode = create` 且对象编码方式为「自动编码」时，后端把 `code` 字段标上；前端灰显、显示「系统自动编码」，不提交值 |
| `hidden` | boolean | false | 布局隐藏：不渲染，但值照常回显、提交（如表单设计时隐藏的字段仍需带默认值） |
| `span` | integer | 1 | 在分组栅格中占几列，1 ≤ `span` ≤ 分组列数 |
| `defaultValue` | 值 | null | 表头字段：仅 `mode = create` 时由前端填入初始值；子表列：新增行时填入（新建、编辑都适用）。类型同 3.1 |
| `rules` | FieldRules | — | 校验规则，见 4.3 |
| `width` | integer ≥ 1 | — | 列宽（像素），仅子表列有意义，表头字段忽略（1.1） |

**字段权限**（F-K07）由后端在下发前应用：

- 角色**不可见**的字段：从 `fields` 与 `groups` 中整体**移除**，记录数据中也不返回其值（不是 `hidden: true`，避免泄露）
- 角色**只读**的字段：`readonly: true`

### 4.2 分组与布局

- `groups` 按数组顺序自上而下展示；组内字段按 `fields` 数组顺序、按 `columns` 列从左到右排布，`span` 占多列
- 每个字段**恰好属于一个分组**（含 `hidden` 字段）；分组的 `fields` 只能引用 `fields` 中存在的 `key`
- `columns`（表单级与分组级）取值 1–4；分组省略时取表单级
- `code` 在表单内唯一，小写下划线；标题用 `titleKey` / `title`

### 4.3 校验规则 `FieldRules`

PRD F-K02 要求「页面上的必填、长度、范围校验与保存时的服务端校验结果一致」，所以下面每条规则的判定方法都是两端共同的定义，实现必须逐字遵守。

| 规则 | 适用类型 | 判定 | 错误码（见第 8 节） |
| --- | --- | --- | --- |
| `required`（字段属性） | 除 `formula` 外全部 | 值为 `null`、缺省、空字符串、只含空白的字符串、空数组时视为「未填」 | `validation.required` |
| `minLength` / `maxLength` | `text`、`textarea` | 按 **Unicode 码点**计数（JS `[...s].length`，C# `s.EnumerateRunes().Count()`），不做裁剪 | `validation.min_length` / `validation.max_length` |
| `min` / `max` | `integer`、`decimal` | 闭区间；值以十进制字符串给出（如 `"0"`、`"99999.5"`），比较按精确十进制，不经过浮点 | `validation.min` / `validation.max` |
| `pattern` | `text` | **整串匹配**：两端都按 `^(?:pattern)$` 匹配；语法限于 ECMAScript 正则（JS 不加 `u` 标志；C# 用 `RegexOptions.ECMAScript`，并设置匹配超时） | `validation.pattern` |
| （类型本身） | `integer` | 必须是整数且在安全范围内 | `validation.integer` |
| （类型本身） | `decimal` | 必须匹配 `^-?\d{1,12}(\.\d{1,6})?$`（`numeric(18,6)`），小数位数不超过 `scale` | `validation.decimal` / `validation.decimal_scale` |
| （类型本身） | `date`、`datetime` | 格式见 3.1，且是合法日期 | `validation.date` |
| （类型本身） | `select`、`multiSelect` | 值必须在 `options` 中；新录入或变更的值不能是 `disabled` 选项 | `validation.option_invalid` |
| （类型本身） | `multiReference` | 必须是不重复的 UUID 数组；每一项的存在 / 启用同 `reference`（仅后端能判定） | `validation.reference_invalid` / `common.record.disabled` |
| （类型本身） | `reference` | 被引用记录存在且启用（仅后端能判定） | `common.record.disabled` / `validation.reference_invalid` |

- 只有「有值」时才检查类型、长度、范围、正则；「未填」只由 `required` 判定
- **每个字段只报第一条错误**，检查顺序固定为：必填 → 值的类型（整数、小数格式、日期、选项、引用 ID）→ 小数位数 → 最少 / 最多字数 → 最小 / 最大值 → 正则
- 小数：整数部分 1–12 位且格式正确、但小数位数超过 `scale`（省略按 6）时报 `validation.decimal_scale`；其余格式错误（如 `1.`、`.5`、`+1`、`1e3`、首尾空白、整数部分超过 12 位）报 `validation.decimal`
- 停用选项：值与修改前的值相同时放行；多选逐项判断，原来就有的停用选项可以保留，新增的不行
- 共用用例：`samples/validation-cases.json` 逐条给出字段、值、修改前的值与期望错误，前端（FE-005）与后端（BE-009）的校验实现都必须通过这批用例
- 规则只出现在适用的类型上，后端不得下发不适用的规则（检查器会报错）
- `pattern` 的出错文案是通用的「格式不正确」；租户自定义的正则不附带自定义文案（1.0 不支持）

**服务端额外校验**（前端不重复，结果同样以字段错误返回）：引用记录有效性、编码唯一、只读字段被修改（`perm.field.readonly`）、提交了不可见或不存在的字段（`perm.field.readonly`）、业务规则。

### 4.4 明细子表 `details`

主从结构（BOM 行、工艺路线工序行，F-K02「明细子表的列」）。决策见 ADR 0057。

| 属性 | 类型 | 说明 |
| --- | --- | --- |
| `key` | string | 子表在记录数据中的路径，camelCase，如 `lines`（`values.lines` 为对象数组）；不能与表头字段重名 |
| `objectCode` | string | 明细行对应的业务对象，如 `basedata.bom_line`。行的自定义字段、字段权限都按它配置 |
| `titleKey` / `title` | string | 子表标题，至少其一 |
| `fields` | FormFieldSchema[] | 子表的列，按显示顺序。`hidden` 即列隐藏（值照常回显、提交），`span` 无意义，`width` 为列宽；列的 `key` 规则同表头（预置 camelCase、自定义 `ext.{编码}`） |
| `minRows` / `maxRows` | integer | 行数限制，可省略；省略 `maxRows` 即不限行数 |
| `readonly` | boolean | 整个子表只读：不能增删行、不能调序、不能编辑 |
| `layout` | `"table"` \| `"picker"` | 1.2。省略即 `table`。`picker`：子表主体渲染为多选控件，已选目标即各行 `pickerColumn` 的值（多选引用的表达，ADR 0064） |
| `pickerColumn` | string | 1.2。`layout = "picker"` 时必填：本子表中 `type = reference` 的列 `key`；只出现在选择器子表上 |

**行数据**：每行 `{ "id": UUID | null, …列值, "ext": { …自定义列值 } }`，行内的值路径规则与表头相同；新行 `id` 为 `null`。行的先后即数组顺序。行号类的预置列（如 BOM「行号」）为只读列，由服务端保存时按数组顺序重排，新行保存前为空。

**保存语义**：整单提交全部行，服务端按 `id` 对比——`id` 为 `null` 的新增；有 `id` 的修改（`id` 不属于本单据时该行报 `validation.row_unknown`）；库里有而请求里没有的删除。**并发控制只用表头 `version`**：任何行的变化都会使表头版本变化，行不单独携带版本。

**列权限**：角色不可见的列从 `fields` 与行数据中整体移除；只读的列 `readonly: true`（同 4.1）。

**选择器子表（1.2）**：数据格式与保存语义同上，不变。要求：
- `fields` 只能有 `pickerColumn` 一列，不支持额外列（行级自定义字段、其他业务列）；选择器子表所对应的行对象不开放行级自定义字段。随对象带出的信息放在被引用的基础资料上，由候选项 `label` 显示。多业务列的子表（工艺路线工序行、BOM 行）保持 `table`。
- 增删选择即增删行；同一次编辑中取消后选回同一目标，复用原行 `id`；目标不得重复（`validation.duplicated`）。
- `pickerColumn` 对角色不可见时，服务端把**整个选择器子表**从 `details` 中移除（检查器要求选择列必在 `fields` 中）；表单设计里 `hidden` 的选择列由前端处理。两者都不渲染该子表，提交时**不带该子表键**（服务端把未提交的子表视为未修改）；`pickerColumn` 或整个子表 `readonly` 时仅展示已选项，提交时同样不带该子表键。
- 已选目标已停用时保留该行并标注，依据 `detailAttrs.<子表key>.<行id>.<列key>.isEnabled === false`；新增选择时候选里没有停用项。

**其他**：子表列中不再嵌套子表；列表与导出只针对表头（按明细查询由业务模块提供专用接口）。

--- | --- | --- |
| `key` | string | 子表在记录数据中的路径，如 `lines`（`values.lines` 为对象数组） |
| `titleKey` / `title` | string | 子表标题 |
| `fields` | FormFieldSchema[] | 子表的列；`hidden` 即列隐藏，`span` 无意义 |
| `minRows` / `maxRows` | integer | 行数限制，可省略 |
| `readonly` | boolean | 整个子表只读 |

子表字段的错误路径写作 `lines[3].qty`（下标从 0 开始）。每行带 `id`（新行为 `null`），用于后端区分新增 / 修改 / 删除。

---

## 5. 列表 Schema `ListSchema`

```jsonc
{
  "schemaVersion": "1.1",
  "objectCode": "basedata.material",
  "listCode": "basedata.material.default",
  "revision": "r-20261210-0001",
  "fields": [ /* ListFieldSchema[]：当前用户可见、可作为列的全部字段 */ ],
  "columns": [ { "key": "code", "width": 140, "fixed": "left" } ],   // 默认视图的列，按顺序
  "defaultSort": [ { "field": "code", "direction": "asc" } ],
  "pageSizes": [20, 50, 100, 200],
  "defaultPageSize": 20,
  "export": { "enabled": true, "syncMaxRows": 5000 }
}
```

### 5.1 列表字段 `ListFieldSchema`

在 `FieldBase` 之上增加：

| 属性 | 类型 | 默认 | 说明 |
| --- | --- | --- | --- |
| `sortable` | boolean | false | 可作为排序字段 |
| `filterable` | boolean | false | 出现在筛选面板（自定义字段对应 F-K01「是否可在列表筛选」） |
| `operators` | FilterOperator[] | — | `filterable` 时必有：本字段允许的运算符，**必须是第 7 节矩阵的子集**；数组第一项为默认运算符 |
| `exportable` | boolean | true | 可导出（F-K01「是否可导入导出」） |

`fields` 的范围：当前用户可见的、「可在列表显示」的字段，再加上只用于筛选的字段。列选择器从 `fields` 中选。

### 5.2 列 `ListColumn`

| 属性 | 类型 | 说明 |
| --- | --- | --- |
| `key` | string | 引用 `fields` 中的字段 |
| `width` | integer | 像素宽度，省略时由前端自适应 |
| `fixed` | `left` \| `right` | 冻结列，省略为不冻结 |

`columns` 只列出默认显示的列，顺序即显示顺序；不在其中的字段默认隐藏，用户可在列选择器中打开（F-K03「显示 / 隐藏、顺序、宽度、冻结列」）。

### 5.3 视图 `ListView`（接口：BE-112，决策见 ADR 0035）

F-K03 的个人视图 / 公共视图保存的是「列 + 筛选 + 排序」：

| 属性 | 类型 | 说明 |
| --- | --- | --- |
| `id` | string (UUID) | |
| `name` | string | 用户录入的视图名称（租户数据，不走资源键） |
| `scope` | `personal` \| `public` | 个人视图 / 管理员发布的公共视图 |
| `columns` | ListColumn[] | 同 5.2 |
| `filters` | FilterCondition[] | 同 7.1 |
| `sort` | SortSpec[] | 同 7.3 |

接口 `GET|POST /api/kernel/list-views/{objectCode}`、`PUT|DELETE …/{id}`：响应在上表基础上增加 `version`（修改时带回）与 `editable`（当前用户能否修改 / 删除）。个人视图只有本人可见；公共视图需要权限 `kernel.listview.publish` 才能新增 / 修改 / 删除。保存时按当前用户的列表 Schema 校验，字段不存在、不可筛选 / 排序、运算符不在允许范围返回 400。

视图里引用的字段如果已被删除或对当前用户不可见，前端加载视图时**静默丢弃**这些列、条件和排序。

---

## 6. 记录数据

### 6.1 `RecordData`（读）

表单回显与列表行使用同一结构：

```json
{
  "id": "01939c5e-7c1a-7b3e-9a40-6f1e2d3c4b5a",
  "version": 3,
  "values": {
    "code": "M-0001",
    "categoryId": "01939c5e-0000-7000-8000-000000000101",
    "ext": { "customer_part_no": "CP-778", "colors": ["red", "blue"] }
  },
  "display": {
    "categoryId": "结构件"
  }
}
```

| 属性 | 说明 |
| --- | --- |
| `id` | 记录 UUID |
| `version` | 乐观并发版本号（01 规范 §6：修改接口必须携带并校验）；列表行可省略 |
| `values` | 按 `key` 路径组织的值；自定义字段在 `values.ext` 下。对当前用户不可见的字段不出现 |
| `display` | `reference`、`attachment` 字段的显示文本，键为字段完整 `key`：`reference` 为被引用记录的显示名（字符串，已停用的也照常返回）；`attachment` 为文件名数组。其他类型不出现在这里 |
| `detailDisplay` | 明细行中 `reference`、`attachment` 列的显示文本（1.1）：`{ 子表key: { 行id: { 列key: 文本 } } }`，按行 id 索引，规则同 `display` |
| `attrs` | 表头 `reference` 字段所引用记录的附加属性（1.1）：`{ 字段key: { 属性名: 值 } }`，与候选项的 `attrs` 同构；只在 `fill`、`quantity.unitFrom` 用到时返回 |
| `detailAttrs` | 明细行中 `reference` 列所引用记录的附加属性（1.1）：`{ 子表key: { 行id: { 列key: { 属性名: 值 } } } }`。保留属性 `isEnabled`（布尔，1.2）：所引用记录是否启用，缺省视为启用，用于「已停用」标注 |

`display`、`detailDisplay`、`attrs`、`detailAttrs` 只在读方向出现，保存时不提交。

### 6.2 `SaveRecordRequest`（写）

```json
{ "version": 3, "values": { "code": "M-0001", "ext": { "customer_part_no": "CP-778" } } }
```

- 新建时 `version` 省略；修改时必填，不一致返回 409 `common.concurrency.conflict`
- 前端提交表单中全部字段的当前值（含 `hidden`、`readonly` 字段，原样回传）；`formula` 字段不提交
- 后端规则：只读字段的值与库中值**相同**视为未修改、放行；不同则返回 `perm.field.readonly`。不认识或不可见的字段返回 `perm.field.readonly`（不静默忽略，便于发现前端 Bug 与越权尝试）
- 写接口同样要求 `X-Request-Id`（01 规范 §6）

---

## 7. 筛选、排序、分页

### 7.1 筛选条件 `FilterCondition`

```json
{ "field": "ext.customer_part_no", "operator": "contains", "value": "X" }
```

- `filters` 是条件数组，**条件之间一律为「且」**（1.0 不支持「或」与嵌套；将来以次版本新增 `logic`）
- `field` 必须是列表 Schema 中 `filterable` 的字段，`operator` 必须在该字段的 `operators` 中；否则后端返回 400 `common.request.invalid`。这同时就是方案要求的「筛选字段白名单」

### 7.2 运算符

| `operator` | 含义 | `value` 形式 |
| --- | --- | --- |
| `eq` / `ne` | 等于 / 不等于 | 单值 |
| `contains` / `notContains` | 包含 / 不包含（文本：子串，不区分大小写；多选：含有该选项） | 单值 |
| `startsWith` | 开头是（不区分大小写） | 单值 |
| `in` / `notIn` | 属于 / 不属于（多选：与给定集合有交集 / 无交集） | 数组，至少 1 项，至多 200 项 |
| `gt` / `gte` / `lt` / `lte` | 大于 / 大于等于 / 小于 / 小于等于 | 单值 |
| `between` | 范围 | 二元数组 `[from, to]`，任一端可为 `null` 表示不限；`integer`、`decimal`、`date` 两端都含；**`datetime` 为左闭右开 `[from, to)`** |
| `isEmpty` / `isNotEmpty` | 为空 / 不为空（`null`、空字符串、空数组都算空） | 省略 |

- 「单值」的类型与字段值类型一致（3.1）；`multiSelect` 的单值是一个选项值，`multiReference` 的单值是一个 UUID
- 文本匹配时，后端负责转义 `%`、`_`、`\`；前端原样传用户输入
- `ne`、`notContains`、`notIn` **不包含**空值记录（与 SQL 语义一致）；需要时用户再加 `isEmpty` 条件

**类型 × 运算符矩阵**（权威副本：`samples/filter-operators.json`，两端代码各有一份，测试保证与之一致；数组第一项为默认运算符）：

| 类型 | 可用运算符 |
| --- | --- |
| `text` | `contains`、`eq`、`ne`、`notContains`、`startsWith`、`in`、`isEmpty`、`isNotEmpty` |
| `textarea` | `contains`、`notContains`、`isEmpty`、`isNotEmpty` |
| `integer`、`decimal`、`money` | `eq`、`ne`、`gt`、`gte`、`lt`、`lte`、`between`、`isEmpty`、`isNotEmpty` |
| `date` | `between`、`eq`、`gte`、`lte`、`isEmpty`、`isNotEmpty` |
| `datetime` | `between`、`gte`、`lt`、`isEmpty`、`isNotEmpty` |
| `select`、`reference` | `eq`、`ne`、`in`、`notIn`、`isEmpty`、`isNotEmpty` |
| `multiSelect`、`multiReference` | `contains`、`in`、`notIn`、`isEmpty`、`isNotEmpty` |
| `switch` | `eq` |
| `attachment` | `isEmpty`、`isNotEmpty` |
| `formula` | 按 `formula.resultType` 取上面对应类型的行 |

### 7.3 排序 `SortSpec`

```json
{ "field": "code", "direction": "asc" }
```

- `sort` 是数组，按顺序为第一、第二排序键；`field` 必须 `sortable`
- `direction`：`asc` / `desc`；空值排在最后（两个方向都是）
- 后端总是在最后追加 `id` 作为决胜键，保证翻页稳定
- 请求未给 `sort` 时用 Schema 的 `defaultSort`
- `multiSelect`、`multiReference`、`textarea`、`attachment` 不可排序

### 7.4 列表查询 `ListQueryRequest` / `ListQueryResponse`

```json
{
  "filters": [
    { "field": "categoryId", "operator": "eq", "value": "01939c5e-0000-7000-8000-000000000101" },
    { "field": "ext.customer_part_no", "operator": "contains", "value": "X" }
  ],
  "sort": [{ "field": "code", "direction": "asc" }],
  "page": 1,
  "pageSize": 20
}
```

- 用 `POST /api/{模块}/{资源}/query`（筛选条件是结构化数组，不适合放进查询串；见 ADR 0004）。它是只读操作，不要求 `X-Request-Id`
- 分页沿用 01 规范 §6：`page` 从 1 开始，`pageSize` 默认 20、最大 200；`pageSizes` 中的值都不超过 200
- 响应：`{ "items": RecordData[], "total": 128, "page": 1, "pageSize": 20 }`

### 7.5 导出 `ExportRequest`

```json
{
  "filters": [ /* 同 7.1 */ ],
  "sort": [ /* 同 7.3 */ ],
  "columns": ["code", "name", "categoryId", "ext.customer_part_no"]
}
```

- 导出的是「当前筛选结果」（F-K03、F-K09），所以条件与排序和列表查询完全相同，没有分页
- `columns`：要导出的字段及其顺序，一般取用户当前可见列；只能是 `exportable` 的字段。省略时用 Schema 的默认 `columns`
- 导出列名用字段显示名（3.3），`reference` / `select` 等导出显示文本而不是 ID / 选项值
- 结果行数 ≤ `export.syncMaxRows` 时直接返回 Excel 文件（200，`Content-Disposition: attachment`）；超过时返回 202 `{ "taskId": "…" }`，进入任务中心异步生成（F-K09）
- `export.enabled = false` 时（无导出权限）前端不显示导出按钮，后端返回 403

---

## 8. 校验错误的返回

保存失败统一返回 400 ProblemDetails，外层 `code` 为 `common.validation.failed`（04 规范 §6），逐字段原因放在 `errors[]`：

```json
{
  "status": 400,
  "code": "common.validation.failed",
  "messageKey": "error.common.validation.failed",
  "errors": [
    { "field": "name", "code": "validation.required", "messageKey": "validation.required" },
    { "field": "ext.customer_part_no", "code": "validation.max_length", "messageKey": "validation.max_length", "args": { "max": 20 } },
    { "field": "lines[3].qty", "code": "validation.min", "messageKey": "validation.min", "args": { "min": "0" } }
  ]
}
```

- `field` 是字段完整 `key`；明细子表的错误有三种粒度（1.1），下标为本次提交的数组中的下标（从 0 开始）：

  | 粒度 | 写法 | 例子 | 前端挂到 |
  | --- | --- | --- | --- |
  | 单元格 | `子表key[下标].列key` | `lines[3].qty`、`lines[3].ext.position_no` | 单元格 |
  | 整行 | `子表key[下标]` | `lines[3]`（子项与父项相同、行 id 不属于本单据） | 行首 |
  | 整个子表 | `子表key` | `lines`（行数不足 / 超出、子项重复） | 子表标题旁 |

- 通用规则错误的 `code` 与 `messageKey` 相同，都是 05 规范的 `validation.*` 键；业务错误（如编码重复）用该错误自己的码，`messageKey` 为 `error.` + 码（04 规范 §2）
- 前端把 `errors[]` 按 `field` 挂到对应控件上；`field` 对应不到可见控件时作为表单级提示显示

通用校验键（资源文件 `common.json`）：

| 键 | 参数 | 文案 |
| --- | --- | --- |
| `validation.required` | — | 必填 |
| `validation.min_length` | `min` | 不能少于 {min} 个字 |
| `validation.max_length` | `max` | 不能超过 {max} 个字 |
| `validation.min` | `min` | 不能小于 {min} |
| `validation.max` | `max` | 不能大于 {max} |
| `validation.pattern` | — | 格式不正确 |
| `validation.integer` | — | 请输入整数 |
| `validation.decimal` | — | 请输入数字 |
| `validation.decimal_scale` | `scale` | 最多 {scale} 位小数 |
| `validation.date` | — | 日期格式不正确 |
| `validation.option_invalid` | — | 选项无效 |
| `validation.reference_invalid` | — | 引用的数据不存在 |
| `validation.attachment_type` | — | 不支持该类型的文件 |
| `validation.attachment_size` | `max` | 单个文件不能超过 {max} MB |
| `validation.min_rows` | `min` | 至少 {min} 行 |
| `validation.max_rows` | `max` | 最多 {max} 行 |
| `validation.row_unknown` | — | 该行数据已不存在，请刷新后重试 |

---

## 9. 样例与契约测试

`docs/contracts/samples/` 是契约的一部分，两端测试都读取同一批文件：

| 文件 | 内容 |
| --- | --- |
| `filter-operators.json` | 类型 × 运算符矩阵（第 7.2 节的权威副本） |
| `material.form.json` | 物料编辑表单：预置字段 + 覆盖全部 12 种类型的自定义字段，含「客户料号」（F-K01 验收用例） |
| `material.list.json` | 物料列表：列、筛选、排序、分页、导出 |
| `material.record.json` | 一条物料记录数据（表单回显） |
| `material.query-request.json` | 「物料分类 = 结构件 且 客户料号包含 X」（PRD F-B03 验收用例） |
| `material.query-response.json` | 上面查询的一页结果 |
| `material.export-request.json` | 导出当前筛选结果 |
| `material.validation-problem.json` | 保存失败的 ProblemDetails |
| `bom.form.json` | 带明细子表的 BOM 表单：行号、引用、数量（`quantity.unitFrom`）、`params`、行级自定义字段、列宽 |
| `bom.record.json` | 一条 BOM 记录数据：行数据、`detailDisplay`、`detailAttrs` |
| `bom.save-request.json` | BOM 保存请求：新增一行并调到最前、修改一行、删除一行 |
| `bom.validation-problem.json` | BOM 保存失败：单元格、整行、整个子表三种错误路径 |
| `routing.form.json` | 带明细子表的工艺路线表单：`fill` 带出加工类型、行内计算字段、固定单位的数量 |
| `process.form.json` | 带选择器子表的工序表单（1.2）：`layout: "picker"` + `pickerColumn`，子表只有选择列 |
| `rounding-cases.json` | 数量舍入用例（第 3.5 节）：值、位数、规则 → 结果 |
| `validation-cases.json` | 表单值校验用例（第 4.3 节）：字段、值、修改前的值 → 期望的字段错误 |

**两端测试做的事**

| 端 | 测试 | 检查 |
| --- | --- | --- |
| 后端 | `tests/Platform.Kernel.UnitTests/Schemas/`、`QuantityRoundingTests` | 样例能按 C# 类型严格反序列化（不允许未知属性）且往返序列化不丢信息；`SchemaChecker` 对样例无报错；运算符矩阵与 `filter-operators.json` 一致；`QuantityRounding` 通过 `rounding-cases.json` 全部用例 |
| 前端 | `web/packages/shared/src/schema/*.spec.ts` | `checkFormSchema` / `checkListSchema` 对样例无报错；运算符矩阵与 `filter-operators.json` 一致；`validateField` 通过 `validation-cases.json` 全部用例；`roundQuantity` 通过 `rounding-cases.json` 全部用例 |

两端的检查器（C# `SchemaChecker`、TS `checkFormSchema` / `checkListSchema`）实现同一组结构性约束：版本受支持、`key` 唯一且格式正确、名称至少有资源键或文本之一、类型所需的配置齐全、规则只出现在适用类型上、分组恰好覆盖全部字段、`span` 不超过列数、列 / 排序 / 筛选引用的字段存在且具备相应能力、运算符在矩阵之内；1.1 起还检查子表（`key` 与 `objectCode` 格式、行数限制、列宽）与字段路径（`fill` / `params` / `quantity.unitFrom` 指向存在的字段、`row.` 只用于子表列、`unitFrom` 指向引用字段、`quantity` 只用于小数且两种写法二选一）。BE-009 / BE-010 产出的 Schema 应在测试中通过 `SchemaChecker`；FE-005 / FE-006 开发时用这些样例做模拟数据。

---

## 10. 暂不支持（将来以次版本新增）

- 筛选条件的「或」与嵌套分组
- 动态默认值（如「今天」「当前用户」「当前用户部门」）
- 字段间联动（显示条件、通用级联选项）。1.1 只支持引用字段的 `fill` 带出与 `params` 依赖（3.5）
- 公式的即时试算（公式列保存后回显）
- 租户自定义正则的出错文案
- 多选引用字段（一个字段直接引用多条记录、值为 ID 数组）。多选引用用子表选择器（`layout = "picker"`）表达，见 §4.4
- 列表行级操作按钮（随单据状态机 F-K05 定义）
