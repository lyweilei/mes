import { createAppI18n } from '@mes/shared'
import { flushPromises, mount } from '@vue/test-utils'
import ElementPlus from 'element-plus'
import { describe, expect, it, vi } from 'vitest'

import PrintPreviewDialog from './PrintPreviewDialog.vue'
import { countPdfPages } from './pdf-pages'

const i18n = createAppI18n()
const t = i18n.global.t

const mountDialog = async (props: { url: string | null; pages?: number | null }) => {
  document.body.innerHTML = ''
  const wrapper = mount(PrintPreviewDialog, {
    props,
    global: { plugins: [ElementPlus, i18n] },
    attachTo: document.body,
  })
  await flushPromises()
  return wrapper
}

describe('PrintPreviewDialog', () => {
  it('有地址才显示：标题、共 N 页、PDF 框架', async () => {
    await mountDialog({ url: 'blob:x', pages: 3 })
    const text = document.body.textContent ?? ''
    expect(text).toContain(t('ui.kernel.print_designer.preview_title'))
    expect(text).toContain(t('ui.kernel.print_designer.preview_pages', { count: 3 }))
    expect(document.body.querySelector('iframe')?.getAttribute('src')).toBe('blob:x')
  })

  it('页数读不出来时不显示页数；地址为空不显示弹窗', async () => {
    await mountDialog({ url: 'blob:x', pages: null })
    expect(document.body.querySelector('[data-test="preview-pages"]')).toBeNull()
    await mountDialog({ url: null })
    expect(document.body.querySelector('iframe')).toBeNull()
  })

  it('「关闭」发出 close；「测试打印」调 iframe 的打印', async () => {
    const wrapper = await mountDialog({ url: 'blob:x', pages: 1 })
    const frame = document.body.querySelector('iframe') as HTMLIFrameElement
    const print = vi.fn()
    Object.defineProperty(frame, 'contentWindow', { value: { focus: vi.fn(), print } })
    ;(document.body.querySelector('[data-test="test-print"]') as HTMLElement).click()
    expect(print).toHaveBeenCalledTimes(1)
    ;(document.body.querySelector('[data-test="preview-close"]') as HTMLElement).click()
    expect(wrapper.emitted('close')).toHaveLength(1)
  })
})

describe('countPdfPages', () => {
  it('数页面对象，不把页面树当页', async () => {
    const pdf = new Blob([
      '%PDF-1.7\n1 0 obj<</Type /Pages /Count 2>>endobj\n2 0 obj<</Type /Page>>endobj\n3 0 obj<</Type/Page /Parent 1 0 R>>endobj',
    ])
    expect(await countPdfPages(pdf)).toBe(2)
  })

  it('读不出页面时返回 null', async () => {
    expect(await countPdfPages(new Blob(['not a pdf']))).toBeNull()
  })
})
