import { describe, expect, it } from 'vitest'

import { checkExport, checkFormSchema, checkListQuery, checkListSchema } from './checker'
import { readSample } from './test-samples'
import type {
  FieldSource,
  FieldType,
  FilterCondition,
  FormFieldSchema,
  FormGroup,
  FormSchema,
  JsonValue,
  ListFieldSchema,
  ListSchema,
  QuantityOptions,
} from './types'

// 检查器的反例：与后端 SchemaCheckerTests 一一对应，问题文本两端相同
const form = readSample<FormSchema>('material.form.json')
const list = readSample<ListSchema>('material.list.json')

const text = (key: string, extra: Partial<FormFieldSchema> = {}): FormFieldSchema => ({
  key,
  type: 'text',
  source: 'custom',
  label: 'x',
  ...extra,
})
const group = (code: string, ...fields: string[]): FormGroup => ({ code, title: 'x', fields })
const withExtraField = (field: FormFieldSchema): FormSchema => ({
  ...form,
  fields: [...form.fields, field],
  groups: [...form.groups, group('extra', field.key)],
})
const listField = (key: string): ListFieldSchema => {
  const field = list.fields.find((f) => f.key === key)
  if (!field) throw new Error(`no field ${key}`)
  return field
}
const replaceBomColumn = (
  bom: FormSchema,
  key: string,
  change: (column: FormFieldSchema) => FormFieldSchema,
): FormSchema => ({
  ...bom,
  details: bom.details!.map((detail) => ({
    ...detail,
    fields: detail.fields.map((column) => (column.key === key ? change(column) : column)),
  })),
})
const replaceListField = (field: ListFieldSchema): ListSchema => ({
  ...list,
  fields: list.fields.map((f) => (f.key === field.key ? field : f)),
})

describe('checkFormSchema', () => {
  it('不支持的版本', () => {
    expect(checkFormSchema({ ...form, schemaVersion: '2.0' })).toContainEqual(
      expect.stringMatching(/^schemaVersion:/),
    )
  })

  it('重复的字段键', () => {
    expect(checkFormSchema({ ...form, fields: [...form.fields, form.fields[0]!] })).toContain(
      'fields[code]: duplicate key',
    )
  })

  it.each<[FieldSource, string]>([
    ['system', 'ext.foo'],
    ['system', 'Code'],
    ['custom', 'customer_part_no'],
    ['custom', 'ext.CustomerPartNo'],
  ])('键与来源不符：%s %s', (source, key) => {
    expect(checkFormSchema(withExtraField(text(key, { source })))).toContain(
      `fields[${key}].key: invalid key for source '${source}'`,
    )
  })

  it('缺少名称', () => {
    expect(checkFormSchema(withExtraField(text('ext.no_label', { label: null })))).toContain(
      'fields[ext.no_label]: labelKey or label is required',
    )
  })

  it('非法资源键', () => {
    expect(checkFormSchema(withExtraField(text('ext.k', { labelKey: 'Bad Key' })))).toContain(
      "fields[ext.k].labelKey: 'Bad Key' is not a valid resource key",
    )
  })

  it('单选缺少选项', () => {
    expect(checkFormSchema(withExtraField(text('ext.choice', { type: 'select' })))).toContain(
      "fields[ext.choice].options: required for type 'select'",
    )
  })

  it('选项值重复、非选择类型带选项', () => {
    const dup = text('ext.c', {
      type: 'select',
      options: [
        { value: 'a', label: 'x' },
        { value: 'a', label: 'y' },
      ],
    })
    expect(checkFormSchema(withExtraField(dup))).toContain(
      'fields[ext.c].options: duplicate values',
    )
    const extra = text('ext.t', { options: [{ value: 'a', label: 'x' }] })
    expect(checkFormSchema(withExtraField(extra))).toContain(
      "fields[ext.t].options: not allowed for type 'text'",
    )
  })

  it('引用缺少配置、非引用带配置、配置不合法', () => {
    expect(checkFormSchema(withExtraField(text('ext.ref', { type: 'reference' })))).toContain(
      "fields[ext.ref].reference: required for type 'reference'",
    )
    const bad = text('ext.r', {
      type: 'reference',
      reference: { objectCode: 'Uom', lookupUrl: 'http://x' },
    })
    expect(checkFormSchema(withExtraField(bad))).toEqual([
      "fields[ext.r].reference.objectCode: 'Uom' is invalid",
      'fields[ext.r].reference.lookupUrl: must start with /api/',
    ])
    const misplaced = text('ext.m', {
      reference: { objectCode: 'basedata.uom', lookupUrl: '/api/x' },
      attachment: {},
      formula: { resultType: 'text' },
    })
    expect(checkFormSchema(withExtraField(misplaced))).toEqual([
      "fields[ext.m].reference: not allowed for type 'text'",
      "fields[ext.m].formula: not allowed for type 'text'",
      "fields[ext.m].attachment: not allowed for type 'text'",
    ])
  })

  it('计算字段：结果类型受限、不能必填、不能有默认值', () => {
    const field = text('ext.f', {
      type: 'formula',
      formula: { resultType: 'select' as 'text' },
      required: true,
      defaultValue: 'x',
    })
    expect(checkFormSchema(withExtraField(field))).toEqual([
      "fields[ext.f].formula.resultType: 'select' is not allowed",
      'fields[ext.f]: formula field cannot be required',
      "fields[ext.f].defaultValue: does not match type 'formula'",
    ])
  })

  it('规则用在不适用的类型上', () => {
    const field = text('ext.flag', {
      type: 'switch',
      rules: { maxLength: 10, min: '1', pattern: 'a' },
    })
    expect(checkFormSchema(withExtraField(field))).toEqual([
      'fields[ext.flag].rules: minLength / maxLength only allowed for text / textarea',
      'fields[ext.flag].rules: min / max only allowed for integer / decimal',
      'fields[ext.flag].rules.pattern: only allowed for text',
    ])
  })

  it('长度与范围规则不合法', () => {
    expect(
      checkFormSchema(withExtraField(text('ext.l', { rules: { minLength: 5, maxLength: 2 } }))),
    ).toContain('fields[ext.l].rules: invalid minLength / maxLength')
    const qty = text('ext.qty', { type: 'decimal', rules: { min: '10', max: '1.5' } })
    expect(checkFormSchema(withExtraField(qty))).toContain(
      'fields[ext.qty].rules: min is greater than max',
    )
    const int = text('ext.n', { type: 'integer', rules: { max: '1.5' } })
    expect(checkFormSchema(withExtraField(int))).toContain(
      "fields[ext.n].rules.max: '1.5' is not a valid integer",
    )
  })

  it('正则无法编译', () => {
    expect(
      checkFormSchema(withExtraField(text('ext.p', { rules: { pattern: '([A-Z' } }))),
    ).toContain('fields[ext.p].rules.pattern: not a valid ECMAScript regular expression')
  })

  it.each<[FieldType, JsonValue]>([
    ['text', 123],
    ['integer', 1.5],
    ['decimal', 1.5],
    ['decimal', '1.1234567'],
    ['date', '2026-02-30'],
    ['datetime', '2026-12-01T00:00:00'],
    ['switch', 'true'],
    ['reference', 'not-a-uuid'],
    ['attachment', ['x']],
  ])('默认值类型不符：%s %j', (type, value) => {
    const field = text('ext.v', {
      type,
      defaultValue: value,
      ...(type === 'reference'
        ? { reference: { objectCode: 'basedata.uom', lookupUrl: '/api/x' } }
        : {}),
    })
    expect(checkFormSchema(withExtraField(field))).toContain(
      `fields[ext.v].defaultValue: does not match type '${type}'`,
    )
  })

  it('多选默认值重复或不在选项中', () => {
    const options = [{ value: 'a', label: 'x' }]
    for (const defaultValue of [['a', 'a'], ['b']]) {
      const field = text('ext.m', { type: 'multiSelect', options, defaultValue })
      expect(checkFormSchema(withExtraField(field))).toContain(
        "fields[ext.m].defaultValue: does not match type 'multiSelect'",
      )
    }
  })

  it('小数位数只用于小数且在 0..6', () => {
    expect(checkFormSchema(withExtraField(text('ext.s', { scale: 2 })))).toContain(
      'fields[ext.s].scale: only allowed for decimal / money',
    )
    expect(checkFormSchema(withExtraField(text('ext.d', { type: 'decimal', scale: 7 })))).toContain(
      'fields[ext.d].scale: must be within 0..6',
    )
  })

  it('分组：字段未放入分组、引用未知字段、重复放置、跨度超列数、列数越界', () => {
    expect(checkFormSchema({ ...form, fields: [...form.fields, text('ext.orphan')] })).toContain(
      'fields[ext.orphan]: not placed in any group',
    )
    expect(
      checkFormSchema({ ...form, groups: [...form.groups, group('extra', 'ext.missing')] }),
    ).toContain("groups[extra]: unknown field 'ext.missing'")
    expect(
      checkFormSchema({ ...form, groups: [...form.groups, group('extra', 'code')] }),
    ).toContain("groups[extra]: field 'code' is placed in more than one group")
    expect(checkFormSchema(withExtraField(text('ext.wide', { span: 3 })))).toContain(
      'fields[ext.wide].span: 3 exceeds group columns 2',
    )
    expect(checkFormSchema(withExtraField(text('ext.zero', { span: 0 })))).toContain(
      'fields[ext.zero].span: must be >= 1',
    )
    const badGroup = { ...group('Bad', 'ext.x'), title: null, columns: 5 }
    expect(
      checkFormSchema({
        ...form,
        columns: 0,
        fields: [...form.fields, text('ext.x')],
        groups: [...form.groups, badGroup, badGroup],
      }),
    ).toEqual(
      expect.arrayContaining([
        'columns: must be within 1..4',
        "groups[Bad].code: 'Bad' is invalid",
        'groups[Bad]: duplicate group code',
        'groups[Bad]: titleKey or title is required',
        'groups[Bad].columns: must be within 1..4',
      ]),
    )
  })

  it('明细子表：行数、键重复、标题', () => {
    const bom = readSample<FormSchema>('bom.form.json')
    const detail = bom.details![0]!
    expect(checkFormSchema({ ...bom, details: [{ ...detail, minRows: 5, maxRows: 2 }] })).toContain(
      'details[lines]: invalid minRows / maxRows',
    )
    expect(
      checkFormSchema({ ...bom, details: [detail, { ...detail, titleKey: null, title: null }] }),
    ).toEqual(['details[lines]: duplicate key', 'details[lines]: titleKey or title is required'])
  })

  it('选择器子表：pickerColumn 与单列规则', () => {
    const bom = readSample<FormSchema>('bom.form.json')
    const column = bom.details![0]!.fields.find((c) => c.key === 'childMaterialId')!
    const picker = {
      ...bom.details![0]!,
      minRows: 0,
      layout: 'picker' as const,
      pickerColumn: 'childMaterialId',
      fields: [column],
    }
    const check = (detail: typeof picker | Record<string, unknown>) =>
      checkFormSchema({ ...bom, details: [detail as typeof picker] })

    expect(check(picker)).toEqual([])
    expect(check({ ...picker, pickerColumn: null })).toContain(
      "details[lines]: layout 'picker' requires pickerColumn",
    )
    expect(check({ ...picker, layout: 'table' })).toContain(
      "details[lines]: pickerColumn is only allowed with layout 'picker'",
    )
    expect(check({ ...picker, pickerColumn: 'nope' })).toContain(
      "details[lines]: pickerColumn 'nope' is not a column of this detail",
    )
    expect(check({ ...picker, fields: [{ ...column, type: 'text', reference: null }] })).toContain(
      "details[lines]: pickerColumn 'childMaterialId' must be a reference column",
    )
    expect(check({ ...picker, fields: [...picker.fields, bom.details![0]!.fields[0]!] })).toContain(
      'details[lines]: a picker detail must have exactly one column (the pickerColumn)',
    )
  })

  it('明细子表：行对象代码与列宽', () => {
    const bom = readSample<FormSchema>('bom.form.json')
    const detail = bom.details![0]!
    expect(checkFormSchema({ ...bom, details: [{ ...detail, objectCode: 'BomLine' }] })).toContain(
      "details[lines].objectCode: 'BomLine' is invalid",
    )
    expect(checkFormSchema(replaceBomColumn(bom, 'remark', (c) => ({ ...c, width: 0 })))).toContain(
      'details[lines].fields[remark].width: must be >= 1',
    )
  })

  it('数量舍入：仅 decimal、二选一、位数与规则', () => {
    expect(
      checkFormSchema(
        withExtraField(text('ext.q', { quantity: { scale: 0, roundingRule: 'up' } })),
      ),
    ).toContain('fields[ext.q].quantity: only allowed for decimal')

    const bom = readSample<FormSchema>('bom.form.json')
    const withQuantity = (quantity: QuantityOptions) =>
      checkFormSchema(replaceBomColumn(bom, 'qty', (c) => ({ ...c, quantity })))
    for (const quantity of [
      {},
      { scale: 2 },
      { scale: 2, roundingRule: 'up', unitFrom: 'row.childMaterialId' },
    ] as QuantityOptions[]) {
      expect(withQuantity(quantity)).toContain(
        'details[lines].fields[qty].quantity: give either unitFrom, or both scale and roundingRule',
      )
    }

    expect(
      withQuantity({ scale: 7, roundingRule: 'round' as QuantityOptions['roundingRule'] }),
    ).toEqual([
      'details[lines].fields[qty].quantity.scale: must be within 0..6',
      "details[lines].fields[qty].quantity.roundingRule: 'round' is not supported",
    ])
    expect(withQuantity({ unitFrom: 'row.remark' })).toEqual([
      "details[lines].fields[qty].quantity.unitFrom: 'row.remark' is not a reference field",
    ])
  })

  it('字段路径：row. 只能用于子表列', () => {
    const field: FormFieldSchema = {
      key: 'ext.qty',
      type: 'decimal',
      source: 'custom',
      label: 'x',
      quantity: { unitFrom: 'row.childMaterialId' },
    }
    expect(checkFormSchema(withExtraField(field))).toEqual([
      "fields[ext.qty].quantity.unitFrom: 'row.' path 'row.childMaterialId' is only allowed in detail fields",
    ])
  })

  it('参照查询参数：参数名与来源字段', () => {
    const bom = readSample<FormSchema>('bom.form.json')
    const params = { material_id: 'parentMaterialId', routingId: 'routingId' }
    expect(
      checkFormSchema(
        replaceBomColumn(bom, 'routingStepId', (c) => ({
          ...c,
          reference: { ...c.reference!, params },
        })),
      ),
    ).toEqual([
      "details[lines].fields[routingStepId].reference.params: invalid parameter name 'material_id'",
      "details[lines].fields[routingStepId].reference.params: unknown field 'routingId'",
    ])
  })

  it('参照带出：目标不能是自身或公式字段，且必须存在', () => {
    const routing = readSample<FormSchema>('routing.form.json')
    const fill = { 'row.processId': 'id', 'row.standardHours': 'hours', 'row.missing': 'x' }
    const detail = routing.details![0]!
    const fields = detail.fields.map((c) =>
      c.key === 'processId' ? { ...c, reference: { ...c.reference!, fill } } : c,
    )
    expect(checkFormSchema({ ...routing, details: [{ ...detail, fields }] })).toEqual([
      "details[steps].fields[processId].reference.fill: target 'row.processId' cannot be the field itself or a formula field",
      "details[steps].fields[processId].reference.fill: target 'row.standardHours' cannot be the field itself or a formula field",
      "details[steps].fields[processId].reference.fill: unknown field 'row.missing'",
    ])
  })

  it('表头：对象代码、表单代码、修订号', () => {
    expect(
      checkFormSchema({ ...form, objectCode: 'material', formCode: 'x', revision: ' ' }),
    ).toEqual([
      "objectCode: 'material' is invalid",
      'revision: must not be empty',
      "formCode: 'x' is invalid",
    ])
  })
})

describe('checkListSchema', () => {
  it('运算符不在矩阵内', () => {
    expect(
      checkListSchema(
        replaceListField({ ...listField('ext.customer_part_no'), operators: ['between'] }),
      ),
    ).toContain("fields[ext.customer_part_no]: operator 'between' is not allowed for type 'text'")
  })

  it('可筛选但没有运算符、有运算符但不可筛选、运算符重复', () => {
    expect(
      checkListSchema(replaceListField({ ...listField('ext.customer_part_no'), operators: null })),
    ).toContain('fields[ext.customer_part_no]: filterable field requires operators')
    expect(
      checkListSchema(
        replaceListField({ ...listField('ext.customer_part_no'), filterable: false }),
      ),
    ).toContain('fields[ext.customer_part_no]: operators given but field is not filterable')
    expect(
      checkListSchema(replaceListField({ ...listField('code'), operators: ['eq', 'eq'] })),
    ).toContain('fields[code]: duplicate operators')
  })

  it('多选不可排序', () => {
    expect(
      checkListSchema(replaceListField({ ...listField('ext.colors'), sortable: true })),
    ).toContain("fields[ext.colors]: type 'multiSelect' cannot be sortable")
  })

  it('计算字段按结果类型检查运算符', () => {
    const field: ListFieldSchema = {
      ...listField('ext.unit_weight_kg'),
      filterable: true,
      operators: ['between', 'contains'],
    }
    expect(checkListSchema(replaceListField(field))).toEqual([
      "fields[ext.unit_weight_kg]: operator 'contains' is not allowed for type 'decimal'",
    ])
  })

  it('重复字段', () => {
    expect(checkListSchema({ ...list, fields: [...list.fields, listField('code')] })).toContain(
      'fields[code]: duplicate key',
    )
  })

  it('列、默认排序、分页、导出不合法', () => {
    const schema: ListSchema = {
      ...list,
      listCode: 'bad',
      columns: [...list.columns, { key: 'ext.missing' }, { key: 'code', width: 0 }],
      defaultSort: [{ field: 'spec', direction: 'asc' }],
      pageSizes: [20, 500],
      defaultPageSize: 30,
      export: { enabled: true, syncMaxRows: 0 },
    }
    expect(checkListSchema(schema).sort()).toEqual(
      [
        "listCode: 'bad' is invalid",
        'columns[ext.missing]: unknown field',
        'columns[code]: duplicate column',
        'columns[code].width: must be positive',
        'defaultSort[spec]: field is not sortable',
        'pageSizes: must be non-empty and within 1..200',
        'defaultPageSize: must be one of pageSizes',
        'export.syncMaxRows: must be positive',
      ].sort(),
    )
  })
})

describe('checkListQuery', () => {
  it.each<[FilterCondition, string]>([
    [
      { field: 'ext.remark', operator: 'contains', value: 'x' },
      "filters[0]: field 'ext.remark' is not filterable",
    ],
    [
      { field: 'name', operator: 'isEmpty' },
      "filters[0]: operator 'isEmpty' is not allowed for field 'name'",
    ],
    [
      { field: 'code', operator: 'in', value: [] },
      "filters[0].value: invalid value for operator 'in'",
    ],
    [{ field: 'code', operator: 'eq' }, "filters[0].value: invalid value for operator 'eq'"],
    [
      { field: 'ext.safety_stock', operator: 'between', value: ['1'] },
      "filters[0].value: invalid value for operator 'between'",
    ],
    [
      { field: 'ext.safety_stock', operator: 'gte', value: 1.5 },
      "filters[0].value: invalid value for operator 'gte'",
    ],
    [
      { field: 'ext.colors', operator: 'contains', value: 'green' },
      "filters[0].value: invalid value for operator 'contains'",
    ],
    [
      { field: 'ext.drawings', operator: 'isEmpty', value: 'x' },
      "filters[0].value: invalid value for operator 'isEmpty'",
    ],
    [
      { field: 'categoryId', operator: 'eq', value: 'not-a-uuid' },
      "filters[0].value: invalid value for operator 'eq'",
    ],
    [
      { field: 'createdAt', operator: 'gte', value: '2026-12-01T00:00:00' },
      "filters[0].value: invalid value for operator 'gte'",
    ],
  ])('非法条件 %j', (condition, expected) => {
    expect(checkListQuery(list, { filters: [condition] })).toEqual([expected])
  })

  it('合法的各类条件', () => {
    const filters: FilterCondition[] = [
      { field: 'ext.colors', operator: 'in', value: ['red', 'black'] },
      { field: 'ext.is_key_part', operator: 'eq', value: true },
      { field: 'ext.first_supply_date', operator: 'between', value: [null, '2026-12-31'] },
      { field: 'materialType', operator: 'in', value: ['self_made'] },
    ]
    expect(checkListQuery(list, { filters })).toEqual([])
  })

  it('排序与分页不合法', () => {
    const problems = checkListQuery(list, {
      sort: [
        { field: 'spec', direction: 'asc' },
        { field: 'code', direction: 'asc' },
        { field: 'code', direction: 'desc' },
      ],
      page: 0,
      pageSize: 201,
    })
    expect(problems.sort()).toEqual(
      [
        'sort[spec]: field is not sortable',
        'sort[code]: duplicate sort field',
        'page: must be >= 1',
        'pageSize: must be within 1..200',
      ].sort(),
    )
  })
})

describe('checkExport', () => {
  it('未开启导出、列重复、不可导出、未知列', () => {
    const schema: ListSchema = { ...list, export: { enabled: false, syncMaxRows: 5000 } }
    const problems = checkExport(schema, {
      columns: ['code', 'code', 'ext.drawings', 'ext.missing'],
    })
    expect(problems.sort()).toEqual(
      [
        'export: not enabled',
        'columns[code]: duplicate column',
        'columns[ext.drawings]: field is not exportable',
        'columns[ext.missing]: unknown field',
      ].sort(),
    )
  })
})
