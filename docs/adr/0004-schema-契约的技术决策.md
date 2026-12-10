# ADR 0004：Schema 契约的技术决策

- 状态：已采纳
- 日期：2026-12-10
- 关联：task.md CO-001、`docs/contracts/schema-contract.md`、`src/Platform.Kernel/Schemas/`、`web/packages/shared/src/schema/`

制定表单 / 列表 Schema 契约时，对方案与规范做了以下细化或偏离。

| # | 决策 | 原因 | 放弃的选项 |
| --- | --- | --- | --- |
| 1 | **列表查询与导出用 `POST /{资源}/query`、`POST /{资源}/export`**，偏离 01 规范 §6「查询用 GET」 | 筛选条件是结构化数组（字段 × 运算符 × 单值 / 数组 / 区间），塞进查询串既难读也难校验，还容易碰到 URL 长度上限。`/query` 只读、不要求 `X-Request-Id` | GET + 自定义查询串编码；GET + JSON 编码的 `filter` 参数 |
| 2 | **字段级错误（`errors[]` 的项）用 `validation.*` 作为 `code` 与 `messageKey`**，对 04 规范 §2「`messageKey` = `error.` + 码」做细化：该规则只适用于外层错误与业务类字段错误 | 05 规范已为通用校验文案定义了 `validation.*` 类别；再造一套 `error.common.validation.required` 只会让同一文案有两个键 | 每条校验规则一个 `error.*` 错误码 |
| 3 | **引用与附件的值只放 ID，显示文本放在同级的 `display` 映射里**；读写使用同一个 `values` 结构 | 写入时不必把对象拆回 ID，表单可以原样回传；`display` 只出现在读方向，不会被误当成可写数据 | 值内嵌 `{ id, label }` 对象（读写不对称）；前端逐个反查显示名（N+1 请求） |
| 4 | **整数为 JSON number（限 JS 安全整数），小数为字符串；规则里的 `min` / `max` 一律为十进制字符串** | 与 01 规范「数量按字符串传输」一致；整数字段（天数、次数）在安全范围内用数字更自然；边界值统一为字符串，两端都按精确十进制比较 | 整数也用字符串；边界值用 number |
| 5 | **长度按 Unicode 码点计数，正则整串匹配且限于 ECMAScript 语法**（C# 用 `RegexOptions.ECMAScript`） | 两端的 `string.Length` 都是 UTF-16 码元，遇到生僻字与表情会与数据库 `varchar(n)` 的字符数不一致；.NET 默认正则的 `\d` 等会匹配全角数字，必须限定语法才能保证两端结论一致 | 按 UTF-16 码元计数；正则部分匹配 |
| 6 | **1.0 的筛选条件只有「且」**，没有「或」与嵌套 | PRD F-K03 只要求按条件过滤；扁平结构更容易做白名单校验与索引优化。以后用次版本新增 `logic` 字段即可，不破坏兼容 | 一开始就支持任意嵌套的条件树 |
| 7 | **角色不可见的字段从 Schema 与数据中整体移除**；`hidden: true` 只表示表单布局上的隐藏 | 字段权限是安全边界，只在前端隐藏会泄露数据；布局隐藏的字段仍需要回显与提交（如默认值） | 统一用 `hidden: true` 表达两种隐藏 |
| 8 | **提交了不认识或不可见的字段时返回 `perm.field.readonly`，不静默忽略**；只读字段值未变则放行 | 静默忽略会掩盖前端 Bug 与越权尝试；而前端回传整张表单（含只读字段原值）是最简单的实现，不应因此报错 | 忽略多余字段；要求前端剔除只读字段 |
| 9 | **样例放在 `docs/contracts/samples/`，前后端测试直接读取同一批文件**；后端测试项目把它们复制到输出目录，前端测试用 `node:fs` 读取。前后端 CI 的触发路径都加上该目录 | 样例是契约的一部分，不属于任何一端；放在一端会让另一端的依赖方向别扭 | 放在 `web/packages/shared` 中（后端要跨进前端目录）；两端各存一份（必然漂移） |
| 10 | **两端各自实现检查器与运算符矩阵，用共享样例与 `filter-operators.json` 夹具测试一致**，问题文本两端逐字相同 | 契约很小，手写两份的成本低于引入代码生成；共享夹具让任何一端改动都会让测试失败 | 从 C# 类型生成 TS 类型（NSwag 只覆盖接口载荷，覆盖不到检查逻辑与矩阵）；JSON Schema + 两端校验库 |
| 11 | **C# 契约类型中可选属性一律可空**（`null` = 省略），序列化时省略 `null` | 保证样例「反序列化 → 序列化」往返无损，契约测试可以逐字节比较语义；也避免 `exportable` 这类默认值为 `true` 的布尔被 `WhenWritingDefault` 误删 | 非空属性 + 默认值 |
| 12 | `FieldType.Integer` / `FieldType.Decimal` 用 `[SuppressMessage]` 关闭 CA1720（标识符含类型名） | 枚举成员与契约中的类型名一一对应，改名反而增加理解成本；按 01 规范不使用 `#pragma` | 改名为 `WholeNumber` 等 |
| 13 | **Schema 接口路径定为 `/api/kernel/form-schemas/{objectCode}`、`/api/kernel/list-schemas/{objectCode}`** | Schema 由内核按元数据产出，不属于任何业务模块；业务对象代码本身已带模块前缀 | 每个模块各自暴露 Schema 接口 |
