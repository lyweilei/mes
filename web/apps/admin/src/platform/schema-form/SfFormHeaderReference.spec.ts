import bomForm from '@contracts/bom.form.json'
import { createAppI18n, createFormValues, type FormSchema, type JsonValue } from '@mes/shared'
import { flushPromises, mount } from '@vue/test-utils'
import ElementPlus from 'element-plus'
import { describe, expect, it, vi } from 'vitest'
import { ref } from 'vue'

import SfForm from './SfForm.vue'
import SfReferenceSelect from './SfReferenceSelect.vue'

const i18n = createAppI18n()
const schema = bomForm as unknown as FormSchema

/** 表头引用字段（BOM 的父项物料）必须能在表单里选择，否则新增 BOM 无法通过必填校验 */
function mountCreate(mode: FormSchema['mode']) {
  const lookup = vi.fn(() =>
    Promise.resolve({
      items: [{ id: 'm1', label: 'P-1 电机总成' }],
      total: 1,
      page: 1,
      pageSize: 20,
    }),
  )
  const values = ref<Record<string, JsonValue>>(createFormValues({ ...schema, mode }))
  const wrapper = mount(SfForm, {
    props: {
      schema: { ...schema, mode },
      modelValue: values.value,
      lookup,
      'onUpdate:modelValue': (next: Record<string, JsonValue>) => {
        values.value = next
      },
    },
    global: { plugins: [ElementPlus, i18n] },
  })
  return { wrapper, lookup, values }
}

describe('SfForm 表头引用字段', () => {
  it('新增时父项物料是可搜索的选择框，打开时按 lookupUrl 取候选', async () => {
    const { wrapper, lookup } = mountCreate('create')
    const field = wrapper.find('[data-field="parentMaterialId"]')
    expect(field.find('.el-select').exists()).toBe(true)
    await field.find('.el-select__wrapper').trigger('click')
    await flushPromises()
    expect(lookup).toHaveBeenCalledWith(
      '/api/basedata/materials/lookup',
      expect.objectContaining({ keyword: '', page: 1 }),
    )
  })

  it('查看模式下仍是只读文本', () => {
    const { wrapper } = mountCreate('view')
    expect(wrapper.find('[data-field="parentMaterialId"] .el-select').exists()).toBe(false)
  })

  it('换选后显示刚选的候选项标签，而不是记录原有的显示文本', async () => {
    const { wrapper, values } = mountCreate('edit')
    await wrapper.setProps({ display: { parentMaterialId: '原物料' } })
    const select = wrapper.getComponent(SfReferenceSelect)
    expect(select.props('label')).toBe('原物料')

    select.vm.$emit('update:modelValue', 'm2')
    select.vm.$emit('pick', { id: 'm2', label: 'P-2 新物料' })
    await wrapper.setProps({ modelValue: values.value })
    expect(wrapper.getComponent(SfReferenceSelect).props('label')).toBe('P-2 新物料')
  })
})
