import { createAppI18n } from '@mes/shared'
import { flushPromises, mount } from '@vue/test-utils'
import ElementPlus from 'element-plus'
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'

import { API_CLIENTS, type ApiClients } from '@/platform/api/api-clients'

import PrintDialog from './PrintDialog.vue'
import { PRINT_SYNC_MAX, TOO_MANY_RECORDS, pickDefaultTemplate } from './usePrint'

const i18n = createAppI18n()
const templates = [
  { id: 'a', name: '标签', isDefault: false, version: 1 },
  { id: 'b', name: '路线卡', isDefault: true, version: 1 },
]
const pdf = () => ({ data: new Blob(['%PDF']), status: 200, fileName: 'x.pdf' })

describe('pickDefaultTemplate', () => {
  it('优先默认模板，否则第一套，没有则为空', () => {
    expect(pickDefaultTemplate(templates)).toBe('b')
    expect(pickDefaultTemplate([templates[0]!])).toBe('a')
    expect(pickDefaultTemplate([])).toBeNull()
  })
})

describe('PrintDialog', () => {
  beforeEach(() => {
    URL.createObjectURL = vi.fn(() => 'blob:pdf')
    URL.revokeObjectURL = vi.fn()
  })
  afterEach(() => {
    document.body.innerHTML = ''
  })

  async function setup(ids: string[], kernel: Record<string, unknown>) {
    const wrapper = mount(PrintDialog, {
      props: { open: true, objectCode: 'basedata.material', ids },
      global: {
        plugins: [ElementPlus, i18n],
        provide: { [API_CLIENTS as symbol]: { kernel } as unknown as ApiClients },
      },
      attachTo: document.body,
    })
    await flushPromises()
    return wrapper
  }

  const button = (text: string): HTMLButtonElement | undefined =>
    [...document.body.querySelectorAll('button')].find((b) => b.textContent?.includes(text))

  it('打开后选默认模板并按勾选的记录渲染预览', async () => {
    const kernel = {
      listPrintTemplates: vi.fn(() => Promise.resolve(templates)),
      renderPrint: vi.fn(() => Promise.resolve(pdf())),
    }
    await setup(['r1', 'r2'], kernel)
    expect(kernel.listPrintTemplates).toHaveBeenCalledWith('basedata.material')
    expect(kernel.renderPrint).toHaveBeenCalledWith({
      objectCode: 'basedata.material',
      templateId: 'b',
      ids: ['r1', 'r2'],
    })
    expect(document.body.querySelector('iframe')?.getAttribute('src')).toBe('blob:pdf')
    expect(button('打印')!.disabled).toBe(false)
  })

  it('没有模板时提示去创建，不渲染', async () => {
    const kernel = {
      listPrintTemplates: vi.fn(() => Promise.resolve([])),
      renderPrint: vi.fn(),
    }
    await setup(['r1'], kernel)
    expect(document.body.querySelector('[data-test=no-template]')).not.toBeNull()
    expect(kernel.renderPrint).not.toHaveBeenCalled()
  })

  it('超过同步上限不渲染，改提交后台任务并通知', async () => {
    const ids = Array.from({ length: PRINT_SYNC_MAX + 1 }, (_, i) => `r${i}`)
    const kernel = {
      listPrintTemplates: vi.fn(() => Promise.resolve(templates)),
      renderPrint: vi.fn(),
      enqueuePrintJob: vi.fn(() => Promise.resolve({ taskId: 't1' })),
    }
    const wrapper = await setup(ids, kernel)
    expect(kernel.renderPrint).not.toHaveBeenCalled()
    expect(document.body.querySelector('[data-test=too-many]')).not.toBeNull()

    button('后台打印')!.click()
    await flushPromises()
    expect(kernel.enqueuePrintJob).toHaveBeenCalledWith({
      objectCode: 'basedata.material',
      templateId: 'b',
      ids,
    })
    expect(wrapper.emitted('queued')).toHaveLength(1)
  })

  it('后端判定记录太多时转为后台打印，不当作失败提示', async () => {
    const kernel = {
      listPrintTemplates: vi.fn(() => Promise.resolve(templates)),
      renderPrint: vi.fn(() =>
        Promise.reject({
          status: 422,
          code: TOO_MANY_RECORDS,
          messageKey: 'error.kernel.print.too_many_records',
          traceId: 't',
        }),
      ),
    }
    await setup(['r1'], kernel)
    expect(document.body.querySelector('[data-test=too-many]')).not.toBeNull()
    expect(button('后台打印')).toBeDefined()
  })

  it('换模板重新渲染，旧预览被释放', async () => {
    const kernel = {
      listPrintTemplates: vi.fn(() => Promise.resolve(templates)),
      renderPrint: vi.fn(() => Promise.resolve(pdf())),
    }
    const wrapper = await setup(['r1'], kernel)
    const group = wrapper.findComponent({ name: 'ElRadioGroup' })
    group.vm.$emit('update:modelValue', 'a')
    group.vm.$emit('change', 'a')
    await flushPromises()
    expect(kernel.renderPrint).toHaveBeenLastCalledWith(
      expect.objectContaining({ templateId: 'a' }),
    )
    expect(URL.revokeObjectURL).toHaveBeenCalledWith('blob:pdf')
  })
})
