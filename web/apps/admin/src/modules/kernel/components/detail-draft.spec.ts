import type { FieldDefinitionDto, FormLayoutDetail, Layout } from '@mes/api-client'
import { describe, expect, it } from 'vitest'

import {
  declaredFromSchema,
  detailsToRequest,
  mergeDetails,
  moveDetailColumn,
  validateDetails,
  type DetailDeclared,
} from './detail-draft'
import { draftFromDefinition, emptyFormDraft, toRequest } from './form-draft'

const declared: DetailDeclared[] = [
  {
    key: 'lines',
    objectCode: 'basedata.bom_line',
    titleKey: 'x',
    title: null,
    columnKeys: ['materialId', 'qty', 'remark'],
    pickerColumn: null,
  },
]
const lineFields: FieldDefinitionDto[] = [
  { key: 'materialId', source: 'system', type: 'reference', required: true },
  { key: 'qty', source: 'system', type: 'decimal', required: true },
  { key: 'remark', source: 'system', type: 'text', required: false },
]
const fieldMap = new Map([['lines', lineFields]])

describe('detail-draft', () => {
  it('无设计时按声明顺序放入全部列', () => {
    const [lines] = mergeDetails(undefined, declared)
    expect(lines!.columns.map((column) => column.key)).toEqual(['materialId', 'qty', 'remark'])
    expect(lines!.columns[0]).toMatchObject({ hidden: false, readonly: false, width: null })
  })

  it('已设计的列在前，新增的列追加；声明里没有的列与子表不显示但保留带回', () => {
    const saved: FormLayoutDetail[] = [
      {
        key: 'lines',
        columns: [
          { key: 'gone' },
          { key: 'qty', width: 120, readonly: true },
          { key: 'qty' },
          { key: 'materialId', hidden: true, defaultValue: 'a' },
        ],
      },
      { key: 'removed', columns: [{ key: 'qty' }] },
    ]
    const merged = mergeDetails(saved, declared)
    expect(merged.filter((detail) => !detail.undeclared)).toHaveLength(1)
    expect(merged[0]!.preserved).toEqual([{ at: 0, column: { key: 'gone' } }])
    expect(merged[1]).toMatchObject({ key: 'removed', undeclared: true })
    expect(detailsToRequest(merged)[0]!.columns[0]).toEqual({ key: 'gone' })
    expect(detailsToRequest(merged)[1]).toEqual({ key: 'removed', columns: [{ key: 'qty' }] })
    expect(merged[0]!.columns.map((column) => column.key)).toEqual(['qty', 'materialId', 'remark'])
    expect(merged[0]!.columns[0]).toMatchObject({ width: 120, readonly: true })
    expect(merged[0]!.columns[1]).toMatchObject({ hidden: true, defaultValue: 'a' })
  })

  it('请求只带有意义的列属性', () => {
    const merged = mergeDetails(
      [{ key: 'lines', columns: [{ key: 'qty', width: 90, defaultValue: '1' }] }],
      declared,
    )
    expect(detailsToRequest(merged)[0]!.columns).toEqual([
      { key: 'qty', width: 90, defaultValue: '1' },
      { key: 'materialId' },
      { key: 'remark' },
    ])
  })

  it('列上下移动，边界不动', () => {
    const [lines] = mergeDetails(undefined, declared)
    moveDetailColumn(lines!, 0, -1)
    moveDetailColumn(lines!, 0, 1)
    expect(lines!.columns.map((column) => column.key)).toEqual(['qty', 'materialId', 'remark'])
    moveDetailColumn(lines!, 2, 1)
    expect(lines!.columns[2]!.key).toBe('remark')
  })

  it('按后端路径报错：列宽、隐藏的必填列需要默认值', () => {
    const [lines] = mergeDetails(undefined, declared)
    lines!.columns[0]!.hidden = true
    lines!.columns[1]!.width = 0
    const paths = (): string[] => validateDetails([lines!], fieldMap).map((error) => error.field)
    expect(paths()).toEqual(['details[0].columns[0].defaultValue', 'details[0].columns[1].width'])
    lines!.columns[0]!.defaultValue = 'x'
    lines!.columns[1]!.width = 80
    expect(paths()).toEqual([])
  })

  it('未声明的列保存时放回原位置', () => {
    const merged = mergeDetails(
      [{ key: 'lines', columns: [{ key: 'secret' }, { key: 'qty' }, { key: 'remark' }] }],
      declared,
    )
    moveDetailColumn(merged[0]!, 0, 1)
    const keys = detailsToRequest(merged)[0]!.columns.map((column) => column.key)
    expect(keys[0]).toBe('secret')
    expect(keys.sort()).toEqual(['materialId', 'qty', 'remark', 'secret'])
  })

  it('选择器子表的选择列隐藏或只读不需要默认值', () => {
    const picker = [{ ...declared[0]!, pickerColumn: 'materialId' }]
    const [lines] = mergeDetails(undefined, picker)
    lines!.columns[0]!.hidden = true
    lines!.columns[0]!.readonly = true
    lines!.columns[1]!.hidden = true
    expect(validateDetails([lines!], fieldMap).map((error) => error.field)).toEqual([
      'details[0].columns[1].defaultValue',
    ])
  })

  it('列宽必须是整数', () => {
    const [lines] = mergeDetails(undefined, declared)
    lines!.columns[2]!.width = 120.5
    expect(validateDetails([lines!], fieldMap).map((error) => error.field)).toEqual([
      'details[0].columns[2].width',
    ])
  })

  it('必填列只读也要有默认值；小数默认值须是数值串', () => {
    const [lines] = mergeDetails(undefined, declared)
    lines!.columns[0]!.readonly = true
    lines!.columns[1]!.defaultValue = 'abc'
    const paths = (): string[] => validateDetails([lines!], fieldMap).map((error) => error.field)
    expect(paths()).toEqual([
      'details[0].columns[0].defaultValue',
      'details[0].columns[1].defaultValue',
    ])
    lines!.columns[0]!.readonly = false
    lines!.columns[1]!.defaultValue = '1.5'
    expect(paths()).toEqual([])
  })

  it('从表单 Schema 取声明，随表单草稿提交', () => {
    const list = declaredFromSchema([
      {
        key: 'lines',
        objectCode: 'basedata.bom_line',
        titleKey: 't',
        fields: [{ key: 'qty', type: 'decimal', source: 'system' }],
      },
      {
        key: 'users',
        objectCode: 'x.user_line',
        layout: 'picker' as unknown as Layout,
        pickerColumn: 'userId',
        fields: [{ key: 'userId', type: 'reference', source: 'system' }],
      },
    ])
    expect(list[1]!.pickerColumn).toBe('userId')
    list.pop()
    expect(list).toEqual([
      {
        key: 'lines',
        objectCode: 'basedata.bom_line',
        titleKey: 't',
        pickerColumn: null,
        title: null,
        columnKeys: ['qty'],
      },
    ])
    expect(declaredFromSchema(null)).toEqual([])
    const draft = draftFromDefinition({
      id: 'f',
      name: 'n',
      isDefault: false,
      roleIds: [],
      columns: 2,
      groups: [],
      details: [],
      version: 1,
    })
    draft.details = mergeDetails([], list)
    expect(toRequest(draft).details).toEqual([{ key: 'lines', columns: [{ key: 'qty' }] }])
    expect(toRequest(emptyFormDraft([], 'x')).details).toEqual([])
  })
})
