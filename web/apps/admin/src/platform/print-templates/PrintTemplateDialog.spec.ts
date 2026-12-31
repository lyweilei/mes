import type { PrintTemplateSummaryDto } from '@mes/api-client'
import { createAppI18n } from '@mes/shared'
import { flushPromises, mount } from '@vue/test-utils'
import ElementPlus from 'element-plus'
import { createPinia, setActivePinia } from 'pinia'
import { beforeEach, describe, expect, it, vi } from 'vitest'

import { API_CLIENTS, type ApiClients } from '@/platform/api/api-clients'
import { usePermissionStore } from '@/platform/permission/permission.store'

import PrintTemplateButton from './PrintTemplateButton.vue'
import PrintTemplateDialog from './PrintTemplateDialog.vue'
import { MAX_TEMPLATES } from './usePrintTemplateList'

const i18n = createAppI18n()
const t = i18n.global.t

const row = (
  id: string,
  patch: Partial<PrintTemplateSummaryDto> = {},
): PrintTemplateSummaryDto => ({
  id,
  name: `模板${id}`,
  isDefault: false,
  isSystem: false,
  isLegacy: false,
  version: 1,
  ...patch,
})

function setup(list: PrintTemplateSummaryDto[]) {
  const pinia = createPinia()
  setActivePinia(pinia)
  usePermissionStore().apply({ isAdmin: true, codes: [] })
  const api = {
    kernel: {
      listPrintTemplates: vi.fn(() => Promise.resolve(list)),
      copyPrintTemplate: vi.fn(() => Promise.resolve({})),
      setDefaultPrintTemplate: vi.fn(() => Promise.resolve({})),
      deletePrintTemplate: vi.fn(() => Promise.resolve()),
      getPrintFields: vi.fn(() =>
        Promise.resolve({ objectCode: 'basedata.material', fields: [], details: [] }),
      ),
      getPrintTemplate: vi.fn(() => new Promise(() => undefined)),
    },
  }
  return { pinia, api }
}

async function mountDialog(ctx: ReturnType<typeof setup>) {
  document.body.innerHTML = ''
  const wrapper = mount(PrintTemplateDialog, {
    props: { objectCode: 'basedata.material', open: true },
    global: {
      plugins: [ElementPlus, i18n, ctx.pinia],
      provide: { [API_CLIENTS]: ctx.api as unknown as ApiClients },
    },
    attachTo: document.body,
  })
  await flushPromises()
  return wrapper
}

const body = (selector: string): HTMLElement | null => document.body.querySelector(selector)

describe('PrintTemplateDialog', () => {
  beforeEach(() => {
    document.body.innerHTML = ''
  })

  it('列出模板：系统模板与默认标签、数量；系统模板不能编辑和删除', async () => {
    await mountDialog(setup([row('s', { isSystem: true }), row('a', { isDefault: true })]))
    expect(document.body.textContent).toContain(
      t('ui.kernel.print_templates.count', { count: 2, max: MAX_TEMPLATES }),
    )
    expect(body('[data-test="name-s"]')?.parentElement?.textContent).toContain(
      t('ui.kernel.print_templates.system'),
    )
    expect(body('[data-test="name-a"]')?.parentElement?.textContent).toContain(
      t('ui.kernel.print_design.default'),
    )
    expect(body('[data-test="edit-s"]')?.hasAttribute('disabled')).toBe(true)
    expect(body('[data-test="delete-s"]')?.hasAttribute('disabled')).toBe(true)
    expect(body('[data-test="edit-a"]')?.hasAttribute('disabled')).toBe(false)
    expect(body('[data-test="default-a"]')?.hasAttribute('disabled')).toBe(true)
  })

  it('复制与设为默认：调用接口后重新加载列表', async () => {
    const ctx = setup([row('s', { isSystem: true }), row('a')])
    await mountDialog(ctx)
    body('[data-test="copy-s"]')?.click()
    await flushPromises()
    expect(ctx.api.kernel.copyPrintTemplate).toHaveBeenCalledWith('s', {})
    body('[data-test="default-a"]')?.click()
    await flushPromises()
    expect(ctx.api.kernel.setDefaultPrintTemplate).toHaveBeenCalledWith('a')
    expect(ctx.api.kernel.listPrintTemplates).toHaveBeenCalledTimes(3)
  })

  it('系统模板链接复制一份', async () => {
    const ctx = setup([row('s', { isSystem: true, name: '物料标签' })])
    await mountDialog(ctx)
    body('[data-test="copy-link-s"]')?.click()
    await flushPromises()
    expect(ctx.api.kernel.copyPrintTemplate).toHaveBeenCalledWith('s', {})
  })

  it('删除要确认', async () => {
    const ctx = setup([row('a')])
    await mountDialog(ctx)
    body('[data-test="delete-a"]')?.click()
    await flushPromises()
    ;(
      document.body.querySelector('.el-message-box__btns .el-button--primary') as HTMLElement
    ).click()
    await flushPromises()
    expect(ctx.api.kernel.deletePrintTemplate).toHaveBeenCalledWith('a')
  })

  it('达到 50 个上限：新建与复制都不可用', async () => {
    const list = Array.from({ length: MAX_TEMPLATES }, (_, i) =>
      row(`t${i}`, { isSystem: i === 0 }),
    )
    await mountDialog(setup(list))
    expect(body('[data-test="new-template"]')?.hasAttribute('disabled')).toBe(true)
    expect(body('[data-test="copy-t1"]')?.hasAttribute('disabled')).toBe(true)
    expect(body('[data-test="copy-link-t0"]')?.className).toContain('is-disabled')
  })

  it('编辑与新建进入全屏设计器', async () => {
    await mountDialog(setup([row('a')]))
    body('[data-test="new-template"]')?.click()
    await flushPromises()
    expect(body('[data-test="template-editor"]')).not.toBeNull()
  })
})

describe('PrintTemplateButton', () => {
  const mountButton = (objectCode: string | null, admin: boolean) => {
    const pinia = createPinia()
    setActivePinia(pinia)
    usePermissionStore().apply({ isAdmin: admin, codes: [] })
    document.body.innerHTML = ''
    return mount(PrintTemplateButton, {
      props: { objectCode },
      global: {
        plugins: [ElementPlus, i18n, pinia],
        provide: { [API_CLIENTS]: {} as unknown as ApiClients },
      },
      attachTo: document.body,
    })
  }

  it('登记了打印对象且有设计权限才显示', () => {
    expect(
      mountButton('basedata.material', true).find('[data-test="print-template-button"]').exists(),
    ).toBe(true)
    expect(mountButton(null, true).find('[data-test="print-template-button"]').exists()).toBe(false)
    expect(
      mountButton('basedata.material', false).find('[data-test="print-template-button"]').exists(),
    ).toBe(false)
  })
})
