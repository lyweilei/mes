import { describe, expect, it } from 'vitest'

import { checkExport, checkListQuery } from './checker'
import { MAX_IN_VALUES } from './contract'
import {
  FILTER_TOO_MANY_VALUES,
  buildFilters,
  createFilterDraft,
  emptyFilterValue,
  filterOperatorsOf,
  isFilterComplete,
  toExportRequest,
  type FilterDraft,
} from './filters'
import { readSample } from './test-samples'
import type { ExportRequest, ListFieldSchema, ListQueryRequest, ListSchema } from './types'

const schema = readSample<ListSchema>('material.list.json')
const queryRequest = readSample<ListQueryRequest>('material.query-request.json')
const exportRequest = readSample<ExportRequest>('material.export-request.json')

const field = (key: string) => schema.fields.find((item) => item.key === key) as ListFieldSchema

describe('筛选草稿', () => {
  it('新建草稿取 Schema 给出的第一个运算符', () => {
    expect(createFilterDraft(field('ext.safety_stock'))).toEqual({
      field: 'ext.safety_stock',
      operator: 'between',
      value: [null, null],
    })
    expect(createFilterDraft(field('status'))).toEqual({
      field: 'status',
      operator: 'in',
      value: [],
    })
    expect(createFilterDraft(field('code')).value).toBeNull()
  })

  it('不可筛选的字段没有运算符', () => {
    expect(filterOperatorsOf(field('ext.unit_weight_kg'))).toEqual([])
    expect(createFilterDraft(field('ext.unit_weight_kg')).operator).toBe('eq')
  })

  it('运算符对应的空值', () => {
    expect(emptyFilterValue('in')).toEqual([])
    expect(emptyFilterValue('between')).toEqual([null, null])
    expect(emptyFilterValue('isEmpty')).toBeNull()
  })

  it.each<[FilterDraft, boolean]>([
    [{ field: 'code', operator: 'contains', value: null }, false],
    [{ field: 'code', operator: 'contains', value: '  ' }, false],
    [{ field: 'code', operator: 'contains', value: 'X' }, true],
    [{ field: 'status', operator: 'in', value: [] }, false],
    [{ field: 'ext.safety_stock', operator: 'between', value: [null, ''] }, false],
    [{ field: 'ext.safety_stock', operator: 'between', value: [null, '5'] }, true],
    [{ field: 'ext.safety_stock', operator: 'between' }, false],
    [{ field: 'spec', operator: 'isEmpty' }, true],
  ])('是否填写完整 %j → %s', (draft, expected) => {
    expect(isFilterComplete(draft)).toBe(expected)
  })
})

describe('buildFilters', () => {
  it('还原契约样例的查询条件（PRD F-B03 验收用例），并通过检查器', () => {
    const drafts: FilterDraft[] = (queryRequest.filters ?? []).map((condition) => ({
      ...condition,
    }))
    const { filters, errors } = buildFilters(schema, drafts)
    expect(errors.every((error) => error === null)).toBe(true)
    expect(filters).toEqual(queryRequest.filters)
    expect(checkListQuery(schema, { ...queryRequest, filters })).toEqual([])
  })

  it('忽略未填完的条件，丢弃失效字段与不允许的运算符', () => {
    const { filters, errors } = buildFilters(schema, [
      { field: 'code', operator: 'contains', value: '' },
      { field: 'ext.removed', operator: 'eq', value: 'x' },
      { field: 'code', operator: 'ne', value: 'x' },
      { field: 'ext.unit_weight_kg', operator: 'eq', value: '1' },
      { field: 'name', operator: 'eq', value: 'A' },
    ])
    expect(filters).toEqual([{ field: 'name', operator: 'eq', value: 'A' }])
    expect(errors).toEqual([null, null, null, null, null])
  })

  it('不需要值的运算符不带 value', () => {
    const { filters } = buildFilters(schema, [
      { field: 'spec', operator: 'isNotEmpty', value: 'ignored' },
    ])
    expect(filters).toEqual([{ field: 'spec', operator: 'isNotEmpty' }])
  })

  it('范围的空端补为 null，集合去重', () => {
    const { filters } = buildFilters(schema, [
      { field: 'ext.first_supply_date', operator: 'between', value: ['', '2026-12-31'] },
      { field: 'status', operator: 'in', value: ['draft', 'draft', 'active'] },
    ])
    expect(filters).toEqual([
      { field: 'ext.first_supply_date', operator: 'between', value: [null, '2026-12-31'] },
      { field: 'status', operator: 'in', value: ['draft', 'active'] },
    ])
  })

  it('手工输入的值按字段类型检查，不合法的给出字段错误且不提交', () => {
    const { filters, errors } = buildFilters(schema, [
      { field: 'ext.safety_stock', operator: 'between', value: ['1.2345', null] },
      { field: 'ext.safety_stock', operator: 'gte', value: 'abc' },
      { field: 'ext.first_supply_date', operator: 'between', value: ['2026-02-30', null] },
      { field: 'name', operator: 'eq', value: 'A' },
    ])
    expect(filters).toEqual([{ field: 'name', operator: 'eq', value: 'A' }])
    expect(errors.map((error) => error?.code ?? null)).toEqual([
      'validation.decimal_scale',
      'validation.decimal',
      'validation.date',
      null,
    ])
  })

  it('多选字段的单值是一个选项值', () => {
    const { filters, errors } = buildFilters(schema, [
      { field: 'ext.colors', operator: 'contains', value: 'red' },
      { field: 'ext.colors', operator: 'contains', value: 'green' },
    ])
    expect(filters).toEqual([{ field: 'ext.colors', operator: 'contains', value: 'red' }])
    expect(errors[1]?.code).toBe('validation.option_invalid')
  })

  it('停用的选项可以用来筛选已有数据', () => {
    const custom: ListSchema = {
      ...schema,
      fields: schema.fields.map((item) =>
        item.key === 'status'
          ? { ...item, options: item.options?.map((option) => ({ ...option, disabled: true })) }
          : item,
      ),
    }
    const { filters } = buildFilters(custom, [
      { field: 'status', operator: 'eq', value: 'disabled' },
    ])
    expect(filters).toHaveLength(1)
  })

  it('集合超过上限时报错', () => {
    const many = Array.from({ length: MAX_IN_VALUES + 1 }, (_, index) => `C-${index}`)
    const { filters, errors } = buildFilters(schema, [
      { field: 'code', operator: 'in', value: many },
    ])
    expect(filters).toEqual([])
    expect(errors[0]).toMatchObject({
      field: 'code',
      code: FILTER_TOO_MANY_VALUES,
      args: { max: MAX_IN_VALUES },
    })
  })
})

describe('toExportRequest', () => {
  it('还原契约样例的导出请求，并通过检查器', () => {
    const request = toExportRequest(
      schema,
      exportRequest.filters ?? [],
      exportRequest.sort ?? [],
      exportRequest.columns ?? [],
    )
    expect(request).toEqual(exportRequest)
    expect(checkExport(schema, request)).toEqual([])
  })

  it('只导出可导出的列；无排序时不带 sort', () => {
    const request = toExportRequest(schema, [], [], ['code', 'ext.drawings', 'name'])
    expect(request).toEqual({ filters: [], columns: ['code', 'name'] })
  })
})
