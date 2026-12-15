import { createAppI18n } from '@mes/shared'
import { flushPromises, mount } from '@vue/test-utils'
import ElementPlus from 'element-plus'
import { afterEach, describe, expect, it, vi } from 'vitest'

import FormulaEditor from './FormulaEditor.vue'

const i18n = createAppI18n()
const t = i18n.global.t

const problem = (code: string, args: Record<string, unknown>) => ({
  status: 400,
  code: `kernel.formula.${code}`,
  messageKey: `error.kernel.formula.${code}`,
  args,
  traceId: 't',
})

function mountEditor(props: Record<string, unknown> = {}) {
  return mount(FormulaEditor, {
    props: { modelValue: 'ROUND([qty], 2)', fields: [{ key: 'qty', label: 'Qty' }], ...props },
    global: { plugins: [ElementPlus, i18n] },
    attachTo: document.body,
  })
}

afterEach(() => {
  document.body.innerHTML = ''
})

describe('FormulaEditor', () => {
  it('显示公式文本，函数名、字段引用带高亮', () => {
    const wrapper = mountEditor()
    expect(wrapper.find('.cm-content').text()).toBe('ROUND([qty], 2)')
    expect(wrapper.find('.cm-content span').exists()).toBe(true)
    wrapper.unmount()
  })

  it('外部改值时同步到编辑器', async () => {
    const wrapper = mountEditor()
    await wrapper.setProps({ modelValue: 'ABS(1)' })
    expect(wrapper.find('.cm-content').text()).toBe('ABS(1)')
    wrapper.unmount()
  })

  it('点击函数说明里的函数，在光标处插入并更新 v-model', async () => {
    const wrapper = mountEditor({ modelValue: '' })
    await wrapper.find('.el-collapse-item__header').trigger('click')
    const round = [...wrapper.findAll('.formula-editor__item button')].find((b) =>
      b.text().startsWith('ROUND('),
    )!
    await round.trigger('click')
    expect(wrapper.emitted('update:modelValue')?.at(-1)).toEqual(['ROUND()'])
    wrapper.unmount()
  })

  it('validate：检查通过返回 true；失败返回 false 并显示后端错误文案', async () => {
    const checker = vi
      .fn()
      .mockResolvedValueOnce(undefined)
      .mockRejectedValueOnce(problem('unknown_field', { field: 'nope' }))
    const wrapper = mountEditor({ checker })
    const editor = wrapper.vm as unknown as { validate: () => Promise<boolean> }

    expect(await editor.validate()).toBe(true)
    expect(checker).toHaveBeenCalledWith('ROUND([qty], 2)')
    await flushPromises()
    expect(wrapper.find('.formula-editor__status').text()).toBe(t('ui.kernel.formula.check_ok'))

    expect(await editor.validate()).toBe(false)
    await flushPromises()
    expect(wrapper.find('.formula-editor__status').text()).toBe(
      t('error.kernel.formula.unknown_field', { field: 'nope' }),
    )
    wrapper.unmount()
  })

  it('检查没能完成（网络等非业务错误）时 validate 返回 false，不当作通过', async () => {
    const checker = vi.fn().mockRejectedValue(new TypeError('Failed to fetch'))
    const wrapper = mountEditor({ checker })
    const editor = wrapper.vm as unknown as { validate: () => Promise<boolean> }
    expect(await editor.validate()).toBe(false)
    wrapper.unmount()
  })

  it('检查期间公式又被改了：旧结果不代表现在的公式，validate 返回 false', async () => {
    let finish: () => void = () => {}
    const checker = vi.fn(() => new Promise<void>((resolve) => (finish = resolve)))
    const wrapper = mountEditor({ checker })
    const editor = wrapper.vm as unknown as { validate: () => Promise<boolean> }
    const pending = editor.validate()
    await wrapper.setProps({ modelValue: 'ABS(' })
    finish()
    expect(await pending).toBe(false)
    wrapper.unmount()
  })

  it('空公式或没有 checker 时 validate 直接通过，不调用检查', async () => {
    const checker = vi.fn()
    const empty = mountEditor({ modelValue: '  ', checker })
    expect(await (empty.vm as unknown as { validate: () => Promise<boolean> }).validate()).toBe(
      true,
    )
    expect(checker).not.toHaveBeenCalled()
    empty.unmount()

    const plain = mountEditor()
    expect(await (plain.vm as unknown as { validate: () => Promise<boolean> }).validate()).toBe(
      true,
    )
    plain.unmount()
  })

  it('只读：不显示函数说明区', () => {
    const wrapper = mountEditor({ readonly: true })
    expect(wrapper.find('.el-collapse').exists()).toBe(false)
    wrapper.unmount()
  })
})
