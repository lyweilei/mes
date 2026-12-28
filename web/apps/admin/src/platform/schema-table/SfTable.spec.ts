import listSample from '@contracts/material.list.json'
import responseSample from '@contracts/material.query-response.json'
import {
  createAppI18n,
  type ExportRequest,
  type FilterDraft,
  type ListQueryRequest,
  type ListQueryResponse,
  type ListSchema,
} from '@mes/shared'
import { flushPromises, mount } from '@vue/test-utils'
import ElementPlus, { ElPagination } from 'element-plus'
import { describe, expect, it, vi } from 'vitest'
import { h } from 'vue'
import * as VxeTable from 'vxe-table'

import SfColumnPicker from './SfColumnPicker.vue'
import SfFilterPanel from './SfFilterPanel.vue'
import SfTable from './SfTable.vue'
import type { ExportResult } from './types'

const schema = listSample as unknown as ListSchema
const response = responseSample as unknown as ListQueryResponse
const i18n = createAppI18n()
const t = i18n.global.t

function mountTable(
  options: {
    schema?: ListSchema
    query?: (request: ListQueryRequest) => Promise<ListQueryResponse>
    exportData?: (request: ExportRequest) => Promise<ExportResult>
    rowActions?: boolean
    selectable?: boolean
  } = {},
) {
  const query = vi.fn(options.query ?? (() => Promise.resolve(response)))
  const wrapper = mount(SfTable, {
    props: {
      schema: options.schema ?? schema,
      query,
      exportData: options.exportData,
      selectable: options.selectable,
    },
    slots: options.rowActions
      ? {
          rowActions: ({ row }: { row: { id: string } }) => h('i', { class: 'row-action' }, row.id),
        }
      : {},
    global: { plugins: [ElementPlus, VxeTable, i18n] },
    attachTo: document.body,
  })
  return { wrapper, query }
}

/** vxe-table 的渲染有异步与定时器 */
const settle = async () => {
  await flushPromises()
  await new Promise((resolve) => setTimeout(resolve, 50))
  await flushPromises()
}

const headers = (wrapper: ReturnType<typeof mountTable>['wrapper']) =>
  wrapper
    .findAll('.vxe-table--header-wrapper.body--wrapper .vxe-header--column .vxe-cell--title')
    .map((cell) => cell.text())

const lastRequest = (query: ReturnType<typeof mountTable>['query']) =>
  query.mock.calls.at(-1)?.[0] as ListQueryRequest

async function applyFilters(
  wrapper: ReturnType<typeof mountTable>['wrapper'],
  drafts: FilterDraft[],
) {
  const panel = wrapper.findComponent(SfFilterPanel)
  panel.vm.$emit('update:modelValue', drafts)
  await flushPromises()
  panel.vm.$emit('search')
  await settle()
}

describe('SfTable 渲染', () => {
  it('首次加载按默认排序与每页条数查询', async () => {
    const { query } = mountTable()
    await settle()
    expect(query).toHaveBeenCalledTimes(1)
    expect(lastRequest(query)).toEqual({
      filters: [],
      sort: [{ field: 'code', direction: 'asc' }],
      page: 1,
      pageSize: 20,
    })
  })

  it('按 Schema 的默认列渲染表头：文本优先于资源键', async () => {
    const { wrapper } = mountTable()
    await settle()
    expect(headers(wrapper)).toEqual([
      t('field.basedata.material.code'),
      t('field.basedata.material.name'),
      '规格',
      t('field.basedata.material.default_routing_id'),
      t('field.basedata.material.material_type'),
      t('field.basedata.material.uom'),
      '客户料号',
      t('field.basedata.material.status'),
    ])
  })

  it('单元格：引用取 display，选项取名称，空值显示占位', async () => {
    const { wrapper } = mountTable()
    await settle()
    const text = wrapper.find('.vxe-table--body-wrapper').text()
    expect(text).toContain('M-0102')
    expect(text).toContain('结构件')
    expect(text).toContain(t('enum.basedata.material_type.self_made'))
    expect(text).toContain('XA-102')
    expect(wrapper.findAll('.sf-table-cell').some((cell) => cell.text() === '-')).toBe(true)
  })

  it('不支持的契约主版本拒绝渲染且不查询', async () => {
    const { wrapper, query } = mountTable({ schema: { ...schema, schemaVersion: '2.0' } })
    await settle()
    expect(wrapper.find('.el-result').exists()).toBe(true)
    expect(query).not.toHaveBeenCalled()
  })

  it('行操作插槽', async () => {
    const { wrapper } = mountTable({ rowActions: true })
    await settle()
    expect(wrapper.findAll('.row-action').map((item) => item.text())).toContain(
      response.items[0]?.id,
    )
  })
})

describe('SfTable 筛选、排序、分页', () => {
  it('查询时提交填写完整的条件并回到第一页', async () => {
    const { wrapper, query } = mountTable()
    await settle()
    await applyFilters(wrapper, [
      { field: 'categoryId', operator: 'eq', value: '01939c5e-0000-7000-8000-000000000101' },
      { field: 'ext.customer_part_no', operator: 'contains', value: 'X' },
      { field: 'name', operator: 'eq', value: null },
    ])
    expect(lastRequest(query).filters).toEqual([
      { field: 'categoryId', operator: 'eq', value: '01939c5e-0000-7000-8000-000000000101' },
      { field: 'ext.customer_part_no', operator: 'contains', value: 'X' },
    ])
    expect(lastRequest(query).page).toBe(1)
  })

  it('条件值不合法时在条件下显示错误、不查询', async () => {
    const { wrapper, query } = mountTable()
    await settle()
    await applyFilters(wrapper, [{ field: 'ext.safety_stock', operator: 'gte', value: 'abc' }])
    expect(query).toHaveBeenCalledTimes(1)
    expect(wrapper.find('.sf-filter-panel__error').text()).toBe(t('validation.decimal'))
  })

  it('重置清空条件并重新查询', async () => {
    const { wrapper, query } = mountTable()
    await settle()
    await applyFilters(wrapper, [{ field: 'name', operator: 'eq', value: 'A' }])
    wrapper.findComponent(SfFilterPanel).vm.$emit('reset')
    await settle()
    expect(lastRequest(query).filters).toEqual([])
    expect(wrapper.findComponent(SfFilterPanel).props('modelValue')).toEqual([])
  })

  it('点击表头排序为远程排序；取消排序时不带 sort', async () => {
    const { wrapper, query } = mountTable()
    await settle()
    const table = wrapper.findComponent({ name: 'VxeTable' })
    table.vm.$emit('sort-change', { field: 'name', order: 'desc' })
    await settle()
    expect(lastRequest(query).sort).toEqual([{ field: 'name', direction: 'desc' }])

    table.vm.$emit('sort-change', { field: 'name', order: null })
    await settle()
    expect(lastRequest(query)).not.toHaveProperty('sort')
  })

  it('翻页沿用已生效的条件；改每页条数回到第一页', async () => {
    const { wrapper, query } = mountTable()
    await settle()
    await applyFilters(wrapper, [{ field: 'name', operator: 'eq', value: 'A' }])

    const pagination = wrapper.findComponent(ElPagination)
    pagination.vm.$emit('update:current-page', 3)
    pagination.vm.$emit('change', 3, 20)
    await settle()
    expect(lastRequest(query)).toMatchObject({
      page: 3,
      pageSize: 20,
      filters: [{ field: 'name', operator: 'eq', value: 'A' }],
    })

    pagination.vm.$emit('update:page-size', 50)
    pagination.vm.$emit('change', 3, 50)
    await settle()
    expect(lastRequest(query)).toMatchObject({ page: 1, pageSize: 50 })
  })

  it('只采用最后一次请求的结果', async () => {
    const resolvers: ((value: ListQueryResponse) => void)[] = []
    const { wrapper } = mountTable({
      query: () => new Promise((resolve) => resolvers.push(resolve)),
    })
    await settle()
    await applyFilters(wrapper, [{ field: 'name', operator: 'eq', value: 'A' }])
    resolvers[1]?.({ ...response, items: [], total: 0 })
    await settle()
    resolvers[0]?.(response)
    await settle()
    expect(wrapper.find('.vxe-table--body-wrapper').text()).not.toContain('M-0102')
    expect(wrapper.find('.el-pagination__total').text()).toContain('0')
  })
})

describe('SfTable 接口失败', () => {
  const problem = {
    status: 400,
    code: 'common.request.invalid',
    messageKey: 'error.common.request.invalid',
    traceId: 't-1',
  }

  it('查询失败时提示错误、保留当前行、结束加载', async () => {
    let fail = false
    const { wrapper } = mountTable({
      query: () => (fail ? Promise.reject(problem) : Promise.resolve(response)),
    })
    await settle()
    fail = true
    await applyFilters(wrapper, [{ field: 'name', operator: 'eq', value: 'A' }])
    expect(document.body.textContent).toContain(t('error.common.request.invalid'))
    expect(wrapper.find('.vxe-table--body-wrapper').text()).toContain('M-0102')
    expect(wrapper.findComponent({ name: 'VxeTable' }).props('loading')).toBe(false)
  })

  it('导出失败时提示错误并恢复导出按钮', async () => {
    const { wrapper } = mountTable({
      exportData: () =>
        Promise.reject({
          ...problem,
          status: 422,
          code: 'kernel.export.too_many_rows',
          messageKey: 'error.kernel.export.too_many_rows',
          args: { max: 5000 },
        }),
    })
    await settle()
    await wrapper.find('.sf-table__export').trigger('click')
    await settle()
    expect(document.body.textContent).toContain(
      t('error.kernel.export.too_many_rows', { max: 5000 }),
    )
    expect(wrapper.find('.sf-table__export').classes()).not.toContain('is-loading')
  })
})

describe('SfTable 列与导出', () => {
  it('列选择器打开的列追加显示，恢复默认列', async () => {
    const { wrapper } = mountTable()
    await settle()
    const picker = wrapper.findComponent(SfColumnPicker)
    picker.vm.$emit('update:modelValue', [{ key: 'code' }, { key: 'ext.safety_stock' }])
    await settle()
    expect(headers(wrapper)).toEqual([t('field.basedata.material.code'), '安全库存'])
  })

  it('导出当前已生效的条件、排序与可见列（不可导出的列除外）', async () => {
    const exportData = vi.fn(() => Promise.resolve())
    const { wrapper } = mountTable({ exportData })
    await settle()
    await applyFilters(wrapper, [{ field: 'name', operator: 'eq', value: 'A' }])
    wrapper
      .findComponent(SfColumnPicker)
      .vm.$emit('update:modelValue', [{ key: 'code' }, { key: 'ext.drawings' }])
    await settle()

    await wrapper.find('.sf-table__export').trigger('click')
    await settle()
    expect(exportData).toHaveBeenCalledWith({
      filters: [{ field: 'name', operator: 'eq', value: 'A' }],
      sort: [{ field: 'code', direction: 'asc' }],
      columns: ['code'],
    })
  })

  it('异步导出时提示到任务中心下载', async () => {
    const { wrapper } = mountTable({ exportData: () => Promise.resolve({ taskId: 't-1' }) })
    await settle()
    await wrapper.find('.sf-table__export').trigger('click')
    await settle()
    expect(document.body.textContent).toContain(t('ui.kernel.schema_table.export.queued'))
  })

  it('未开放导出时不显示导出按钮', async () => {
    const { wrapper } = mountTable({
      schema: { ...schema, export: { enabled: false, syncMaxRows: 0 } },
      exportData: () => Promise.resolve(),
    })
    await settle()
    expect(wrapper.find('.sf-table__export').exists()).toBe(false)
  })

  it('Schema 变化时恢复默认视图并重新查询', async () => {
    const { wrapper, query } = mountTable()
    await settle()
    await applyFilters(wrapper, [{ field: 'name', operator: 'eq', value: 'A' }])
    await wrapper.setProps({ schema: { ...schema, revision: 'r-2', defaultPageSize: 50 } })
    await settle()
    expect(lastRequest(query)).toMatchObject({ filters: [], page: 1, pageSize: 50 })
  })
})

describe('SfTable 勾选', () => {
  it('默认没有勾选列；selectable 时勾选与全选通过 selectionChange 给出记录 ID，清除后为空', async () => {
    const plain = mountTable()
    await settle()
    expect(plain.wrapper.find('.vxe-cell--checkbox').exists()).toBe(false)

    const { wrapper } = mountTable({ selectable: true })
    await settle()
    const boxes = wrapper.findAll('.vxe-body--row .vxe-cell--checkbox')
    expect(boxes.length).toBe(response.items.length)

    await boxes[0]!.trigger('click')
    await settle()
    expect(wrapper.emitted('selectionChange')?.at(-1)?.[0]).toEqual([response.items[0]!.id])

    await wrapper.find('.vxe-header--row .vxe-cell--checkbox').trigger('click')
    await settle()
    expect(wrapper.emitted('selectionChange')?.at(-1)?.[0]).toEqual(response.items.map((r) => r.id))
    ;(wrapper.vm as unknown as { clearSelection: () => void }).clearSelection()
    await settle()
    expect(wrapper.emitted('selectionChange')?.at(-1)?.[0]).toEqual([])
  })

  it('翻页后勾选其他页的记录，给出的 ID 含之前页的勾选', async () => {
    const other = { ...response.items[0]!, id: 'page-2-row' }
    const query = (request: ListQueryRequest) =>
      Promise.resolve({
        ...response,
        total: 40,
        items: request.page === 1 ? response.items : [other],
      })
    const { wrapper } = mountTable({ selectable: true, query })
    await settle()
    await wrapper.findAll('.vxe-body--row .vxe-cell--checkbox')[0]!.trigger('click')
    await settle()

    const pagination = wrapper.findComponent(ElPagination)
    pagination.vm.$emit('update:current-page', 2)
    pagination.vm.$emit('change', 2, 20)
    await settle()
    await wrapper.findAll('.vxe-body--row .vxe-cell--checkbox')[0]!.trigger('click')
    await settle()
    expect(wrapper.emitted('selectionChange')?.at(-1)?.[0]).toEqual([
      response.items[0]!.id,
      'page-2-row',
    ])
    ;(wrapper.vm as unknown as { clearSelection: () => void }).clearSelection()
    await settle()
    expect(wrapper.emitted('selectionChange')?.at(-1)?.[0]).toEqual([])
    // 清空后再勾选，不应带回之前页的勾选
    await wrapper.findAll('.vxe-body--row .vxe-cell--checkbox')[0]!.trigger('click')
    await settle()
    expect(wrapper.emitted('selectionChange')?.at(-1)?.[0]).toEqual(['page-2-row'])
  })

  it('应用视图重建表格时通知清空勾选', async () => {
    const { wrapper } = mountTable({ selectable: true })
    await settle()
    await wrapper.findAll('.vxe-body--row .vxe-cell--checkbox')[0]!.trigger('click')
    await settle()
    await wrapper.setProps({ schema: { ...schema, revision: 'r-3' } })
    await settle()
    expect(wrapper.emitted('selectionChange')?.at(-1)?.[0]).toEqual([])
  })
})
