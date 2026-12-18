import { createAppI18n, type FormFieldSchema } from '@mes/shared'
import { flushPromises, mount } from '@vue/test-utils'
import ElementPlus from 'element-plus'
import { describe, expect, it, vi } from 'vitest'

import { REFERENCE_LOOKUP } from '@/platform/schema-table/types'

import SfMultiReferenceSelect from './SfMultiReferenceSelect.vue'

const field: FormFieldSchema = {
  key: 'departmentIds',
  type: 'multiReference',
  source: 'system',
  label: '所属部门',
  reference: { objectCode: 'basedata.department', lookupUrl: '/api/basedata/departments/lookup' },
}

function mountSelect(modelValue: string[], labels?: string[]) {
  const lookup = vi.fn(() =>
    Promise.resolve({
      items: [
        { id: 'd1', label: '装配' },
        { id: 'd2', label: '总装' },
      ],
      total: 2,
      page: 1,
      pageSize: 20,
    }),
  )
  const wrapper = mount(SfMultiReferenceSelect, {
    props: { field, modelValue, labels },
    global: {
      plugins: [ElementPlus, createAppI18n()],
      provide: { [REFERENCE_LOOKUP as symbol]: lookup },
    },
  })
  return { wrapper, lookup }
}

describe('SfMultiReferenceSelect', () => {
  it('已选值用 display 名称显示，打开时按 lookupUrl 取候选', async () => {
    const { wrapper, lookup } = mountSelect(['d9'], ['财务部'])
    await flushPromises()
    expect(wrapper.html()).toContain('财务部')
    await wrapper.find('.el-select__wrapper').trigger('click')
    await flushPromises()
    expect(lookup).toHaveBeenCalledWith(
      '/api/basedata/departments/lookup',
      expect.objectContaining({ keyword: '', page: 1 }),
    )
  })

  it('选择后提交 ID 数组', async () => {
    const { wrapper } = mountSelect([])
    const select = wrapper.getComponent({ name: 'ElSelect' })
    select.vm.$emit('update:modelValue', ['d1', 'd2'])
    await flushPromises()
    expect(wrapper.emitted('update:modelValue')?.[0]).toEqual([['d1', 'd2']])
    expect(wrapper.emitted('change')).toHaveLength(1)
  })
})
