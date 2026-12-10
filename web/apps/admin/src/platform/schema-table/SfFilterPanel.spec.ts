import listSample from '@contracts/material.list.json'
import {
  createAppI18n,
  type FilterDraft,
  type FilterOperator,
  type JsonValue,
  type ListFieldSchema,
  type ListSchema,
} from '@mes/shared'
import { flushPromises, mount, type VueWrapper } from '@vue/test-utils'
import ElementPlus, { ElOption, ElSelect } from 'element-plus'
import { describe, expect, it, vi } from 'vitest'

import SfFilterInput from './SfFilterInput.vue'
import SfFilterPanel from './SfFilterPanel.vue'
import SfFilterValue from './SfFilterValue.vue'
import { REFERENCE_LOOKUP, type ReferenceLookup } from './types'

const schema = listSample as unknown as ListSchema
const i18n = createAppI18n()
const t = i18n.global.t

const field = (key: string) => schema.fields.find((item) => item.key === key) as ListFieldSchema

function mountPanel(initial: FilterDraft[] = [], lookup?: ReferenceLookup) {
  const wrapper = mount(SfFilterPanel, {
    props: {
      schema,
      modelValue: initial,
      'onUpdate:modelValue': (next: FilterDraft[]) => void wrapper.setProps({ modelValue: next }),
    },
    global: { plugins: [ElementPlus, i18n], provide: { [REFERENCE_LOOKUP]: lookup } },
  })
  return wrapper
}

const drafts = (wrapper: ReturnType<typeof mountPanel>) =>
  wrapper.props('modelValue') as FilterDraft[]

const row = (wrapper: ReturnType<typeof mountPanel>, index: number) =>
  wrapper.find(`[data-filter="${index}"]`)

/** 行内的下拉：0 字段，1 运算符，其后为值 */
const selectIn = (wrapper: ReturnType<typeof mountPanel>, index: number, at: number) =>
  row(wrapper, index).findAllComponents(ElSelect)[at]

/** 行内下拉的选项属性 */
function optionProps(
  wrapper: ReturnType<typeof mountPanel>,
  index: number,
  at: number,
  prop: 'value' | 'label',
): unknown[] {
  const select = row(wrapper, index).findAllComponents(ElSelect)[at]
  return select
    ? select
        .findAllComponents(ElOption)
        .map((option: VueWrapper) => (option.props() as Record<string, unknown>)[prop])
    : []
}

describe('SfFilterPanel', () => {
  it('添加条件取第一个可筛选字段与其默认运算符；字段下拉只列出可筛选字段', async () => {
    const wrapper = mountPanel()
    await wrapper.find('.sf-filter-panel__add').trigger('click')
    expect(drafts(wrapper)).toEqual([{ field: 'code', operator: 'contains', value: null }])

    const keys = optionProps(wrapper, 0, 0, 'value')
    expect(keys).toContain('ext.customer_part_no')
    expect(keys).not.toContain('ext.unit_weight_kg')
  })

  it('运算符取字段下发的 operators，名称走资源键', () => {
    const wrapper = mountPanel([{ field: 'status', operator: 'in', value: [] }])
    const labels = optionProps(wrapper, 0, 1, 'label')
    expect(labels).toEqual([
      t('enum.kernel.filter_operator.in'),
      t('enum.kernel.filter_operator.eq'),
    ])
  })

  it('换字段时按新字段重建条件', async () => {
    const wrapper = mountPanel([{ field: 'code', operator: 'contains', value: 'X' }])
    selectIn(wrapper, 0, 0)?.vm.$emit('update:modelValue', 'ext.safety_stock')
    await flushPromises()
    expect(drafts(wrapper)).toEqual([
      { field: 'ext.safety_stock', operator: 'between', value: [null, null] },
    ])
  })

  it('换运算符：值的形状相同则保留，否则清空', async () => {
    const wrapper = mountPanel([{ field: 'code', operator: 'contains', value: 'X' }])
    selectIn(wrapper, 0, 1)?.vm.$emit('update:modelValue', 'eq')
    await flushPromises()
    expect(drafts(wrapper)[0]).toEqual({ field: 'code', operator: 'eq', value: 'X' })

    selectIn(wrapper, 0, 1)?.vm.$emit('update:modelValue', 'in')
    await flushPromises()
    expect(drafts(wrapper)[0]).toEqual({ field: 'code', operator: 'in', value: [] })
  })

  it('输入值写回条件；删除条件', async () => {
    const wrapper = mountPanel([
      { field: 'code', operator: 'contains', value: null },
      { field: 'name', operator: 'eq', value: 'A' },
    ])
    await row(wrapper, 0).find('input.el-input__inner').setValue('M-01')
    expect(drafts(wrapper)[0]?.value).toBe('M-01')

    await row(wrapper, 1).find('.sf-filter-panel__remove').trigger('click')
    expect(drafts(wrapper)).toHaveLength(1)
  })

  it('失效字段的条件不显示', () => {
    const wrapper = mountPanel([{ field: 'ext.removed', operator: 'eq', value: 'x' }])
    expect(wrapper.findAll('.sf-filter-panel__row')).toHaveLength(0)
  })

  it('查询、重置按钮发出事件', async () => {
    const wrapper = mountPanel()
    await wrapper.find('.sf-filter-panel__search').trigger('click')
    await wrapper.find('.sf-filter-panel__reset').trigger('click')
    expect(wrapper.emitted('search')).toHaveLength(1)
    expect(wrapper.emitted('reset')).toHaveLength(1)
  })

  it('显示条件的错误', () => {
    const wrapper = mountPanel([{ field: 'code', operator: 'contains', value: 'X' }])
    void wrapper.setProps({ errors: ['E1'] })
    return flushPromises().then(() =>
      expect(wrapper.find('.sf-filter-panel__error').text()).toBe('E1'),
    )
  })
})

describe('SfFilterValue', () => {
  const mountValue = (props: {
    field: ListFieldSchema
    operator: FilterOperator
    modelValue: JsonValue
  }) => mount(SfFilterValue, { props, global: { plugins: [ElementPlus, i18n] } })

  it('为空类运算符不需要值', () => {
    const wrapper = mountValue({ field: field('spec'), operator: 'isEmpty', modelValue: null })
    expect(wrapper.findComponent(SfFilterInput).exists()).toBe(false)
  })

  it('范围的两端分别输入，任一端可空；数值按字符串写回', async () => {
    const wrapper = mountValue({
      field: field('ext.safety_stock'),
      operator: 'between',
      modelValue: [null, null],
    })
    const inputs = wrapper.findAll('input')
    expect(inputs).toHaveLength(2)
    await inputs[1]?.setValue('12.5')
    expect(wrapper.emitted('update:modelValue')?.at(-1)).toEqual([[null, '12.5']])
  })

  it('集合运算符为多选；单选字段的选项含停用项', () => {
    const wrapper = mountValue({ field: field('status'), operator: 'in', modelValue: [] })
    const select = wrapper.findComponent(ElSelect)
    expect(select.props('multiple')).toBe(true)
    expect(select.findAllComponents(ElOption)).toHaveLength(3)
  })

  it('开关字段的选项为是 / 否', () => {
    const wrapper = mountValue({
      field: field('ext.is_key_part'),
      operator: 'eq',
      modelValue: null,
    })
    const options = wrapper.findComponent(ElSelect).findAllComponents(ElOption)
    expect(options.map((option) => option.props('value'))).toEqual([true, false])
  })

  it('日期字段用日期选择器', () => {
    const wrapper = mountValue({
      field: field('createdAt'),
      operator: 'gte',
      modelValue: '2026-12-01T00:00:00+08:00',
    })
    expect(wrapper.find('.el-date-editor').exists()).toBe(true)
  })

  it('文本的集合运算符可录入多个值', () => {
    const wrapper = mountValue({ field: field('code'), operator: 'in', modelValue: ['M-1'] })
    expect(wrapper.findComponent(ElSelect).props('allowCreate')).toBe(true)
  })
})

describe('SfFilterInput 引用', () => {
  it('打开下拉时按 lookupUrl 查询候选，已选值在候选变化后仍显示名称', async () => {
    const lookup = vi.fn<ReferenceLookup>((_, params) =>
      Promise.resolve({
        items: params.keyword
          ? [{ id: 'b', label: 'B' }]
          : [
              { id: 'a', label: 'A' },
              { id: 'b', label: 'B' },
            ],
        total: 2,
        page: 1,
        pageSize: 20,
      }),
    )
    const wrapper = mount(SfFilterInput, {
      props: { field: field('categoryId'), modelValue: 'a' },
      global: { plugins: [ElementPlus, i18n], provide: { [REFERENCE_LOOKUP]: lookup } },
    })
    const select = wrapper.findComponent(ElSelect)
    select.vm.$emit('visible-change', true)
    await flushPromises()
    expect(lookup).toHaveBeenCalledWith('/api/basedata/material-categories/lookup', {
      keyword: '',
      page: 1,
      pageSize: 20,
    })

    await (select.props('remoteMethod') as (keyword: string) => Promise<void>)('B')
    await flushPromises()
    const options = select.findAllComponents(ElOption).map((option) => option.props('label'))
    expect(options).toEqual(['A', 'B'])
  })

  it('没有候选查询时不报错', async () => {
    const wrapper = mount(SfFilterInput, {
      props: { field: field('categoryId'), modelValue: null },
      global: { plugins: [ElementPlus, i18n] },
    })
    wrapper.findComponent(ElSelect).vm.$emit('visible-change', true)
    await flushPromises()
    expect(wrapper.findComponent(ElSelect).findAllComponents(ElOption)).toHaveLength(0)
  })
})
