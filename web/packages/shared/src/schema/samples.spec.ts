import { describe, expect, it } from 'vitest'

import { loadBuiltinMessages } from '../i18n/messages'

import { checkExport, checkFormSchema, checkListQuery, checkListSchema } from './checker'
import { FILTER_OPERATORS, SCHEMA_CONTRACT_VERSION } from './contract'
import { listSampleFiles, readSample } from './test-samples'
import type {
  ExportRequest,
  FieldError,
  FieldType,
  FormSchema,
  ListQueryRequest,
  ListQueryResponse,
  ListSchema,
  RecordData,
} from './types'

// 契约 §9：样例与前端类型、检查器、运算符矩阵一致（后端 SampleContractTests 做同样的事）
const ALL_TYPES: FieldType[] = [
  'text',
  'textarea',
  'integer',
  'decimal',
  'date',
  'datetime',
  'select',
  'multiSelect',
  'switch',
  'reference',
  'multiReference',
  'attachment',
  'formula',
  'money',
  'image',
]

const materialList = readSample<ListSchema>('material.list.json')

describe('契约样例', () => {
  it('样例清单与契约文档第 9 节一致', () => {
    expect(listSampleFiles().sort()).toEqual([
      'bom.form.json',
      'bom.record.json',
      'bom.save-request.json',
      'bom.validation-problem.json',
      'filter-operators.json',
      'material.export-request.json',
      'material.form.json',
      'material.list.json',
      'material.query-request.json',
      'material.query-response.json',
      'material.record.json',
      'material.validation-problem.json',
      'process.form.json',
      'rounding-cases.json',
      'routing.form.json',
      'validation-cases.json',
    ])
  })

  it.each(['material.form.json', 'bom.form.json', 'routing.form.json', 'process.form.json'])(
    '%s 通过表单检查',
    (file) => {
      const schema = readSample<FormSchema>(file)
      expect(schema.schemaVersion).toBe(SCHEMA_CONTRACT_VERSION)
      expect(checkFormSchema(schema)).toEqual([])
    },
  )

  it('material.list.json 通过列表检查', () => {
    expect(checkListSchema(materialList)).toEqual([])
  })

  it('查询与导出样例符合列表样例', () => {
    expect(
      checkListQuery(materialList, readSample<ListQueryRequest>('material.query-request.json')),
    ).toEqual([])
    expect(
      checkExport(materialList, readSample<ExportRequest>('material.export-request.json')),
    ).toEqual([])
  })

  it('物料表单样例覆盖全部字段类型', () => {
    const form = readSample<FormSchema>('material.form.json')
    expect(new Set(form.fields.map((f) => f.type))).toEqual(new Set(ALL_TYPES))
  })

  it('记录与查询响应样例的值都是列表 / 表单中存在的字段', () => {
    const form = readSample<FormSchema>('material.form.json')
    const formKeys = new Set(form.fields.map((f) => f.key))
    const listKeys = new Set(materialList.fields.map((f) => f.key))
    const keysOf = (record: RecordData) =>
      Object.entries(record.values).flatMap(([key, value]) =>
        key === 'ext' ? Object.keys(value as object).map((k) => `ext.${k}`) : [key],
      )

    const record = readSample<RecordData>('material.record.json')
    expect(keysOf(record).filter((k) => !formKeys.has(k))).toEqual([])
    expect(Object.keys(record.display ?? {}).filter((k) => !formKeys.has(k))).toEqual([])

    const response = readSample<ListQueryResponse>('material.query-response.json')
    for (const item of response.items) {
      expect(keysOf(item).filter((k) => !listKeys.has(k))).toEqual([])
    }
  })

  it('字段错误：通用规则用 validation.* 键，业务错误用 error.<code>', () => {
    const problem = readSample<{ errors: FieldError[] }>('material.validation-problem.json')
    for (const error of problem.errors) {
      const expected = error.code.startsWith('validation.') ? error.code : `error.${error.code}`
      expect(error.messageKey).toBe(expected)
    }
  })

  it('运算符矩阵与 filter-operators.json 一致（含顺序）', () => {
    expect(readSample<Record<string, string[]>>('filter-operators.json')).toEqual(FILTER_OPERATORS)
  })
})

describe('样例中的资源键', () => {
  // 渲染器用样例做模拟数据时，名称与校验文案都要能取到（05 规范：键必须存在于资源文件）
  const messages = loadBuiltinMessages()['zh-CN'] ?? {}
  const collectKeys = (node: unknown): string[] => {
    if (Array.isArray(node)) return node.flatMap(collectKeys)
    if (node === null || typeof node !== 'object') return []
    return Object.entries(node).flatMap(([prop, value]) =>
      /^(label|title|help)Key$/.test(prop) && typeof value === 'string'
        ? [value]
        : collectKeys(value),
    )
  }

  it.each(listSampleFiles())('%s 引用的名称资源键都存在', (file) => {
    expect(collectKeys(readSample(file)).filter((key) => !(key in messages))).toEqual([])
  })

  it('字段错误中的 validation.* 键都存在', () => {
    const problem = readSample<{ errors: FieldError[] }>('material.validation-problem.json')
    const keys = problem.errors.map((e) => e.messageKey).filter((k) => k.startsWith('validation.'))
    expect(keys.filter((key) => !(key in messages))).toEqual([])
  })
})
