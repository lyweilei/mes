import processSample from '@contracts/process.form.json'
import { createAppI18n, type FormSchema, type JsonValue } from '@mes/shared'
import { flushPromises, mount } from '@vue/test-utils'
import ElementPlus from 'element-plus'
import { describe, expect, it } from 'vitest'

import SfDetailPicker from './SfDetailPicker.vue'

const schema = processSample as unknown as FormSchema
const detail = schema.details![0]!
const i18n = createAppI18n()
const A = '01930000-0000-7000-8000-0000000000a1'
const B = '01930000-0000-7000-8000-0000000000a2'
const ROW = '01930000-0000-7000-8000-0000000000c1'

type Row = Record<string, JsonValue>

function mountPicker(rows: Row[], extra: Record<string, unknown> = {}) {
  const lookup = () =>
    Promise.resolve({
      items: [
        { id: A, label: '张三' },
        { id: B, label: '李四' },
      ],
      total: 2,
      page: 1,
      pageSize: 20,
    })
  const state = { rows }
  const wrapper = mount(SfDetailPicker, {
    props: {
      detail,
      modelValue: rows,
      errors: new Map<string, string>(),
      'onUpdate:modelValue': (next: Row[]) => {
        state.rows = next
        void wrapper.setProps({ modelValue: next })
      },
      ...extra,
    },
    global: { plugins: [ElementPlus, i18n], provide: { referenceLookup: undefined } },
  })
  return { wrapper, state, lookup }
}

describe('SfDetailPicker', () => {
  it('回显已选项，停用项带标注', async () => {
    const { wrapper } = mountPicker([{ id: ROW, userId: A }], {
      display: { [ROW]: { userId: '张三' } },
      attrs: { [ROW]: { userId: { isEnabled: false } } },
    })
    await flushPromises()
    expect(wrapper.text()).toContain('张三')
    expect(wrapper.text()).toContain(
      i18n.global.t('ui.kernel.schema_form.picker_disabled', { label: '张三' }),
    )
  })

  it('选择列 hidden 时不渲染', () => {
    const hidden = { ...detail, fields: detail.fields.map((c) => ({ ...c, hidden: true })) }
    const { wrapper } = mountPicker([], { detail: hidden })
    expect(wrapper.find('.el-select').exists()).toBe(false)
  })

  it('只读时禁用', () => {
    const { wrapper } = mountPicker([{ id: ROW, userId: A }], { readonly: true })
    expect(wrapper.find('.el-select__wrapper.is-disabled').exists()).toBe(true)
  })

  it('取消再选沿用原行 id；行与单元格错误显示在选择器下', async () => {
    const { wrapper, state } = mountPicker([{ id: ROW, userId: A }], {
      errors: new Map([['reportUsers[0].userId', '引用无效']]),
    })
    await flushPromises()
    expect(wrapper.findComponent({ name: 'ElFormItem' }).props('error')).toBe('引用无效')
    const select = wrapper.findComponent({ name: 'ElSelect' })
    select.vm.$emit('update:modelValue', [])
    await flushPromises()
    expect(state.rows).toEqual([])
    select.vm.$emit('update:modelValue', [A])
    await flushPromises()
    expect(state.rows).toEqual([{ id: ROW, userId: A }])
  })
})
