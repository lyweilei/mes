import formSample from '@contracts/bom.form.json'
import recordSample from '@contracts/bom.record.json'
import {
  createAppI18n,
  createFormValues,
  toSaveRequest,
  type FormSchema,
  type JsonValue,
  type RecordData,
} from '@mes/shared'
import { flushPromises, mount } from '@vue/test-utils'
import ElementPlus from 'element-plus'
import { describe, expect, it, vi } from 'vitest'
import { ref } from 'vue'

import type { ReferenceLookup } from '@/platform/schema-table/types'

import { applyPick, lookupExtra } from './detail-paths'
import { quantityRule, roundByRule } from './detail-quantity'
import SfForm from './SfForm.vue'
import SfReferenceSelect from './SfReferenceSelect.vue'

const schema = formSample as unknown as FormSchema
const record = recordSample as unknown as RecordData
const detail = schema.details![0]!
const i18n = createAppI18n()
type Values = Record<string, JsonValue>

function mountForm(overrides: { lookup?: ReferenceLookup; mode?: FormSchema['mode'] } = {}) {
  const form: FormSchema = { ...schema, mode: overrides.mode ?? 'edit' }
  const values = ref<Values>(createFormValues(form, record))
  const wrapper = mount(SfForm, {
    props: {
      schema: form,
      modelValue: values.value,
      'onUpdate:modelValue': (next: Values) => {
        values.value = next
        void wrapper.setProps({ modelValue: next })
      },
      display: record.display,
      original: record.values,
      detailDisplay: record.detailDisplay,
      detailAttrs: record.detailAttrs,
      lookup: overrides.lookup,
    },
    global: { plugins: [ElementPlus, i18n] },
  })
  return { wrapper, values }
}

const rowsOf = (values: { value: Values }) => values.value.lines as Values[]

describe('SfForm 明细子表', () => {
  it('按子表列渲染每一行，引用列显示 detailDisplay', async () => {
    const { wrapper } = mountForm()
    expect(wrapper.findAll('tbody tr')).toHaveLength(2)
    await flushPromises()
    expect(wrapper.text()).toContain('定子')
    expect(wrapper.text()).toContain('20 绕线')
  })

  it('新增一行：id 为 null，填入列默认值；删除、调序按数组顺序', async () => {
    const { wrapper, values } = mountForm()
    await wrapper.find('[data-action="add-row"]').trigger('click')
    expect(rowsOf(values)[2]).toMatchObject({ id: null, lossRate: '0', isKeyPart: false })

    await wrapper.findAll('[data-action="remove-row"]')[0]!.trigger('click')
    expect(rowsOf(values).map((row) => row.id)).toEqual([
      '0193a1b2-0000-7000-8000-000000000102',
      null,
    ])
  })

  it('查看模式不显示增删按钮，也没有输入控件', () => {
    const { wrapper } = mountForm({ mode: 'view' })
    expect(wrapper.find('[data-action="add-row"]').exists()).toBe(false)
    expect(wrapper.find('[data-detail="lines"] input').exists()).toBe(false)
  })

  it('validate() 校验行内单元格与行数，错误显示在单元格 / 子表下', async () => {
    const { wrapper, values } = mountForm()
    const rows = rowsOf(values).map((row) => ({ ...row, qty: null }))
    await wrapper.setProps({ modelValue: { ...values.value, lines: rows } })
    const ok = (wrapper.vm as unknown as { validate: () => boolean }).validate()
    await flushPromises()
    expect(ok).toBe(false)
    expect(wrapper.find('[data-cell="0.qty"]').text()).toContain('必填')

    await wrapper.setProps({ modelValue: { ...values.value, lines: [] } })
    ;(wrapper.vm as unknown as { validate: () => boolean }).validate()
    await flushPromises()
    expect(wrapper.find('[data-table-error]').text()).toContain('至少 1 行')
  })

  it('保存请求整单提交全部行', () => {
    const request = toSaveRequest(schema, createFormValues(schema, record), 5)
    expect((request.values.lines as Values[]).map((row) => row.id)).toEqual([
      '0193a1b2-0000-7000-8000-000000000101',
      '0193a1b2-0000-7000-8000-000000000102',
    ])
  })

  it('params 依赖为空时不发候选请求', async () => {
    const lookup = vi
      .fn<ReferenceLookup>()
      .mockResolvedValue({ items: [], total: 0, page: 1, pageSize: 20 })
    const { wrapper } = mountForm({ lookup })
    expect(
      lookupExtra(
        detail.fields.find((c) => c.key === 'routingStepId')!,
        {},
        {},
      ),
    ).toBeNull()
    expect(lookup).not.toHaveBeenCalled()
    wrapper.unmount()
  })
})

describe('明细子表的事件顺序与错误', () => {
  it('选定引用：同一事件里先 update 再 pick，选中的 id 不被旧行覆盖', async () => {
    const { wrapper, values } = mountForm()
    await flushPromises()
    const select = wrapper.findAllComponents(SfReferenceSelect)[0]!
    select.vm.$emit('update:modelValue', 'new-child')
    select.vm.$emit('pick', {
      id: 'new-child',
      label: '新物料',
      attrs: { scale: 1, roundingRule: 'down' },
    })
    await flushPromises()
    expect(rowsOf(values)[0]!.childMaterialId).toBe('new-child')
    expect(rowsOf(values)[0]!.qty).toBe('2')
  })

  it('增删、调序后清除该子表按行下标记的错误', async () => {
    const { wrapper } = mountForm()
    const form = wrapper.vm as unknown as {
      validate: () => boolean
      setErrors: (list: unknown[]) => void
    }
    form.setErrors([
      { field: 'lines[0].qty', code: 'validation.required', messageKey: 'validation.required' },
    ])
    await flushPromises()
    expect(wrapper.find('[data-cell="0.qty"]').text()).toContain('必填')
    await wrapper.find('[data-action="add-row"]').trigger('click')
    expect(wrapper.find('[data-cell="0.qty"]').text()).not.toContain('必填')
  })

  it('只读附件列显示 detailDisplay 中的文件名', async () => {
    const column = { key: 'files', type: 'attachment', source: 'system', label: '附件' } as const
    const form: FormSchema = {
      ...schema,
      details: [{ ...detail, fields: [column] }],
    }
    const wrapper = mount(SfForm, {
      props: {
        schema: form,
        modelValue: { lines: [{ id: 'r1', files: ['f1'] }] },
        detailDisplay: { lines: { r1: { files: ['图纸.pdf'] } } },
      },
      global: { plugins: [ElementPlus, i18n] },
    })
    await flushPromises()
    expect(wrapper.text()).toContain('图纸.pdf')
  })
})

describe('评审回归', () => {
  it('只读数量列不被单位变化改写', () => {
    const readonlyDetail = {
      ...detail,
      fields: detail.fields.map((c) => (c.key === 'qty' ? { ...c, readonly: true } : c)),
    }
    const row: Values = { id: 'r', qty: '1.25' }
    applyPick(
      readonlyDetail,
      row,
      detail.fields.find((c) => c.key === 'childMaterialId')!,
      { scale: 0, roundingRule: 'up' },
      {},
      () => false,
    )
    expect(row.qty).toBe('1.25')
  })

  it('清空单位引用后不再按记录原有单位舍入', async () => {
    const { wrapper, values } = mountForm()
    await flushPromises()
    wrapper.findAllComponents(SfReferenceSelect)[0]!.vm.$emit('pick', null)
    await flushPromises()
    const qty = wrapper.find('[data-cell="0.qty"] input')
    await qty.setValue('1.25')
    await qty.trigger('change')
    expect(rowsOf(values)[0]!.qty).toBe('1.25')
  })
})

describe('明细行内带出与舍入', () => {
  const routing = detail.fields.find((column) => column.key === 'routingStepId')!
  const qty = detail.fields.find((column) => column.key === 'qty')!

  it('params：把依赖字段的当前值作为查询参数；数组值重复同名参数', () => {
    expect(lookupExtra(routing, {}, { parentMaterialId: 'p1' })).toEqual({ materialId: 'p1' })
  })

  it('fill：目标为空或没手动改过才带出；表头目标仅在为空时带出', () => {
    const column = {
      ...routing,
      reference: { ...routing.reference!, fill: { 'row.remark': 'name', header: 'h' } },
    }
    const attrs = { name: '绕线', h: 'x' }
    const row: Values = { id: null, remark: '旧' }
    expect(applyPick(detail, row, column, attrs, {}, () => true)).toEqual([['header', 'x']])
    expect(row.remark).toBe('旧')
    applyPick(detail, row, column, attrs, { header: 'y' }, () => false)
    expect(row.remark).toBe('绕线')
    expect(applyPick(detail, row, column, attrs, { header: 'y' }, () => false)).toEqual([])
  })

  it('数量列随单位变化立即舍入', () => {
    const row: Values = { id: null, childMaterialId: 'c', qty: '1.2345' }
    applyPick(
      detail,
      row,
      detail.fields.find((c) => c.key === 'childMaterialId')!,
      { scale: 2, roundingRule: 'half_up' },
      {},
      () => false,
    )
    expect(row.qty).toBe('1.23')
  })

  it('quantityRule：缺少单位属性时不舍入', () => {
    expect(quantityRule(qty, null)).toBeNull()
    expect(roundByRule('1.239', quantityRule(qty, { scale: 2, roundingRule: 'down' }))).toBe('1.23')
    expect(roundByRule('abc', { scale: 2, rule: 'up' })).toBe('abc')
  })
})
