/**
 * Schema 契约类型（docs/contracts/schema-contract.md）。
 * 与后端 src/Platform.Kernel/Schemas 一一对应；修改须前后端负责人共同评审，并同步两端类型、检查器与样例。
 * 可选属性省略即取契约中的默认值；前端不区分「省略」与 null。
 */

/** 任意 JSON 值 */
export type JsonValue =
  string | number | boolean | null | JsonValue[] | { [key: string]: JsonValue }

/** 字段类型（契约 §3.1） */
export type FieldType =
  | 'text'
  | 'textarea'
  | 'integer'
  | 'decimal'
  | 'date'
  | 'datetime'
  | 'select'
  | 'multiSelect'
  | 'switch'
  | 'reference'
  | 'multiReference'
  | 'attachment'
  | 'formula'

/** 计算字段允许的结果类型（契约 §3.4） */
export type FormulaResultType = 'text' | 'integer' | 'decimal' | 'date' | 'datetime' | 'switch'

/** 字段来源（契约 §3.2） */
export type FieldSource = 'system' | 'custom'

/** 表单模式（契约 §4） */
export type FormMode = 'create' | 'edit' | 'view'

/** 筛选运算符（契约 §7.2） */
export type FilterOperator =
  | 'eq'
  | 'ne'
  | 'contains'
  | 'notContains'
  | 'startsWith'
  | 'in'
  | 'notIn'
  | 'gt'
  | 'gte'
  | 'lt'
  | 'lte'
  | 'between'
  | 'isEmpty'
  | 'isNotEmpty'

/** 排序方向（契约 §7.3） */
export type SortDirection = 'asc' | 'desc'

/** 选项（契约 §3.4） */
export interface FieldOption {
  value: string
  labelKey?: string | null
  label?: string | null
  /** 已停用：已有数据照常显示，新录入不可选 */
  disabled?: boolean | null
}

/** 引用配置（契约 §3.4） */
export interface ReferenceOptions {
  objectCode: string
  /** 候选项查询接口：GET，参数 keyword / page / pageSize */
  lookupUrl: string
  /** 选中后带出：目标字段路径 → 候选项 attrs 中的属性名（契约 §3.5） */
  fill?: Record<string, string> | null
  /** 查询附加参数：参数名 → 来源字段路径（契约 §3.5） */
  params?: Record<string, string> | null
}

/** 数量舍入（契约 §3.5）：要么 unitFrom，要么同时给 scale 与 roundingRule */
export interface QuantityOptions {
  scale?: number | null
  roundingRule?: RoundingRule | null
  /** 指向 reference 字段，取其候选项 attrs 的 scale / roundingRule */
  unitFrom?: string | null
}

/** 舍入规则：half_up 四舍五入（远离零）、up 进位（远离零）、down 舍去（趋零） */
export type RoundingRule = 'half_up' | 'up' | 'down'

/** 附件配置（契约 §3.4） */
export interface AttachmentOptions {
  maxCount?: number | null
  accept?: string[] | null
  maxSizeMb?: number | null
}

/** 计算字段配置（契约 §3.4） */
export interface FormulaOptions {
  resultType: FormulaResultType
}

/** 表单与列表共用的字段描述（契约 §3.4） */
export interface FieldBase {
  /** 预置字段 camelCase；自定义字段 `ext.{编码}`；同时是值路径 */
  key: string
  type: FieldType
  source: FieldSource
  /** 与 label 至少有一个；label 非空时优先 */
  labelKey?: string | null
  label?: string | null
  helpKey?: string | null
  help?: string | null
  options?: FieldOption[] | null
  reference?: ReferenceOptions | null
  attachment?: AttachmentOptions | null
  formula?: FormulaOptions | null
  /** 小数位数 0–6，省略按 6 */
  scale?: number | null
  /** 数量舍入，仅 decimal（契约 §3.5） */
  quantity?: QuantityOptions | null
}

/** 校验规则（契约 §4.3） */
export interface FieldRules {
  /** Unicode 码点计数 */
  minLength?: number | null
  maxLength?: number | null
  /** 十进制字符串，闭区间 */
  min?: string | null
  max?: string | null
  /** ECMAScript 正则，整串匹配 */
  pattern?: string | null
}

/** 表单字段（契约 §4.1） */
export interface FormFieldSchema extends FieldBase {
  required?: boolean | null
  readonly?: boolean | null
  /** 布局隐藏：不渲染，但照常回显、提交 */
  hidden?: boolean | null
  span?: number | null
  /** 明细列宽（像素），仅子表列使用 */
  width?: number | null
  defaultValue?: JsonValue
  rules?: FieldRules | null
}

/** 表单分组（契约 §4.2） */
export interface FormGroup {
  code: string
  titleKey?: string | null
  title?: string | null
  columns?: number | null
  fields: string[]
}

/** 明细子表（契约 §4.4） */
export interface FormDetail {
  key: string
  /** 行对象代码（如 basedata.bom_line），自定义字段挂在行对象上 */
  objectCode: string
  titleKey?: string | null
  title?: string | null
  fields: FormFieldSchema[]
  minRows?: number | null
  maxRows?: number | null
  readonly?: boolean | null
  /** 展示方式（契约 1.2）：缺省 / `table` 为行内编辑表格，`picker` 为多选引用选择器 */
  layout?: DetailLayout | null
  /** `layout = picker` 时必填：本子表唯一的引用列 */
  pickerColumn?: string | null
}

/** 明细子表的展示方式（契约 §4.4） */
export type DetailLayout = 'table' | 'picker'

/** 表单 Schema（契约 §4） */
export interface FormSchema {
  schemaVersion: string
  objectCode: string
  formCode: string
  mode: FormMode
  revision: string
  columns: number
  fields: FormFieldSchema[]
  groups: FormGroup[]
  details?: FormDetail[] | null
}

/** 列表字段（契约 §5.1） */
export interface ListFieldSchema extends FieldBase {
  sortable?: boolean | null
  filterable?: boolean | null
  /** 第一项为默认运算符 */
  operators?: FilterOperator[] | null
  /** 省略为 true */
  exportable?: boolean | null
}

/** 列（契约 §5.2） */
export interface ListColumn {
  key: string
  width?: number | null
  fixed?: 'left' | 'right' | null
}

/** 排序（契约 §7.3） */
export interface SortSpec {
  field: string
  direction: SortDirection
}

/** 导出配置（契约 §7.5） */
export interface ExportOptions {
  enabled: boolean
  syncMaxRows: number
}

/** 列表 Schema（契约 §5） */
export interface ListSchema {
  schemaVersion: string
  objectCode: string
  listCode: string
  revision: string
  fields: ListFieldSchema[]
  columns: ListColumn[]
  defaultSort?: SortSpec[] | null
  pageSizes: number[]
  defaultPageSize: number
  export: ExportOptions
}

/** 筛选条件（契约 §7.1） */
export interface FilterCondition {
  field: string
  operator: FilterOperator
  /** 单值、数组（in / notIn）、二元数组（between）；isEmpty / isNotEmpty 省略 */
  value?: JsonValue
}

/** 列表视图（契约 §5.3） */
export interface ListView {
  id: string
  name: string
  scope: 'personal' | 'public'
  columns: ListColumn[]
  filters?: FilterCondition[] | null
  sort?: SortSpec[] | null
}

/** 记录数据：表单回显与列表行（契约 §6.1） */
export interface RecordData {
  id: string
  version?: number | null
  /** 按字段键路径组织；自定义字段位于 values.ext */
  values: Record<string, JsonValue>
  /** reference（字符串）与 attachment（文件名数组）的显示文本，键为字段完整键 */
  display?: Record<string, string | string[]> | null
  /** 明细显示文本：子表键 → 行 id → 列键 → 文本 */
  detailDisplay?: Record<string, Record<string, Record<string, string | string[]>>> | null
  /** 表头 reference 字段的候选项属性：字段键 → 属性 */
  attrs?: Record<string, Record<string, JsonValue>> | null
  /** 明细 reference 列的候选项属性：子表键 → 行 id → 列键 → 属性 */
  detailAttrs?: Record<string, Record<string, Record<string, Record<string, JsonValue>>>> | null
}

/** 保存请求（契约 §6.2） */
export interface SaveRecordRequest {
  version?: number | null
  values: Record<string, JsonValue>
}

/** 列表查询请求（契约 §7.4） */
export interface ListQueryRequest {
  filters?: FilterCondition[] | null
  sort?: SortSpec[] | null
  page?: number | null
  pageSize?: number | null
}

/** 列表查询响应（契约 §7.4） */
export interface ListQueryResponse {
  items: RecordData[]
  total: number
  page: number
  pageSize: number
}

/** 导出请求（契约 §7.5） */
export interface ExportRequest {
  filters?: FilterCondition[] | null
  sort?: SortSpec[] | null
  columns?: string[] | null
}

/** 字段级错误：ProblemDetails errors[] 的一项（契约 §8） */
export interface FieldError {
  /** 字段完整键；明细行写作 `lines[3].qty` */
  field: string
  code: string
  messageKey: string
  args?: Record<string, JsonValue> | null
}
