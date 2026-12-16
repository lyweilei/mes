import type { PrintFieldsDto, PrintTemplateDto, ProblemDetails } from '@mes/api-client'
import { createAppI18n } from '@mes/shared'
import { flushPromises, mount } from '@vue/test-utils'
import ElementPlus from 'element-plus'
import { createPinia, setActivePinia } from 'pinia'
import { beforeEach, describe, expect, it, vi } from 'vitest'

import { API_CLIENTS, type ApiClients } from '@/platform/api/api-clients'
import { vPermission } from '@/platform/directives/permission'
import { usePermissionStore } from '@/platform/permission/permission.store'

import PrintTemplatePage from './PrintTemplatePage.vue'

const i18n = createAppI18n()
const t = i18n.global.t

const fields: PrintFieldsDto = {
  objectCode: 'basedata.material',
  fields: [{ key: 'code', type: 'text', labelKey: 'field.basedata.material.code' }],
  details: [],
}

const label: PrintTemplateDto = {
  id: 'p1',
  objectCode: 'basedata.material',
  name: '物料标签',
  isDefault: true,
  version: 3,
  layout: {
    paper: { size: 'custom', widthMm: 60, heightMm: 40, marginMm: 0 },
    elements: [
      {
        id: 'e1',
        type: 'barcode',
        band: 'body',
        x: 2,
        y: 2,
        width: 20,
        height: 20,
        text: '{{code}}',
        barcodeFormat: 'qrcode',
      },
    ],
  },
}

const problem = (patch: Partial<ProblemDetails>): ProblemDetails => ({
  status: 400,
  code: 'common.validation.failed',
  messageKey: 'error.common.validation.failed',
  traceId: 'trace-1',
  ...patch,
})

function setup(templates: PrintTemplateDto[] = [label]) {
  const pinia = createPinia()
  setActivePinia(pinia)
  usePermissionStore().apply({ isAdmin: true, codes: [] })
  const api = {
    kernel: {
      listPrintObjects: vi.fn(() => Promise.resolve([{ code: 'basedata.material', details: [] }])),
      getPrintFields: vi.fn(() => Promise.resolve(fields)),
      listPrintTemplates: vi.fn(() =>
        Promise.resolve(
          templates.map((x) => ({
            id: x.id,
            name: x.name,
            isDefault: x.isDefault,
            version: x.version,
          })),
        ),
      ),
      getPrintTemplate: vi.fn((id: string) =>
        Promise.resolve(templates.find((x) => x.id === id) ?? label),
      ),
      createPrintTemplate: vi.fn(() => Promise.resolve({ ...label, id: 'p2', version: 1 })),
      updatePrintTemplate: vi.fn(() => Promise.resolve({ ...label, version: 4 })),
      deletePrintTemplate: vi.fn(() => Promise.resolve()),
      previewPrintLayout: vi.fn(() =>
        Promise.resolve({ data: new Blob(['%PDF']), status: 200, fileName: 'x.pdf' }),
      ),
    },
  }
  return { pinia, api }
}

async function mountPage(ctx: ReturnType<typeof setup>) {
  document.body.innerHTML = ''
  const wrapper = mount(PrintTemplatePage, {
    global: {
      plugins: [ElementPlus, i18n, ctx.pinia],
      directives: { permission: vPermission },
      provide: { [API_CLIENTS]: ctx.api as unknown as ApiClients },
    },
    attachTo: document.body,
  })
  await flushPromises()
  return wrapper
}

const button = (w: ReturnType<typeof mount>, text: string) =>
  w.findAll('button').find((b) => b.text() === text)

describe('PrintTemplatePage', () => {
  beforeEach(() => {
    document.body.innerHTML = ''
    URL.createObjectURL = vi.fn(() => 'blob:preview')
    URL.revokeObjectURL = vi.fn()
  })

  it('取对象的字段与模板，打开第一套并在画布上画出元素', async () => {
    const ctx = setup()
    const wrapper = await mountPage(ctx)
    expect(ctx.api.kernel.getPrintFields).toHaveBeenCalledWith('basedata.material')
    expect(ctx.api.kernel.listPrintTemplates).toHaveBeenCalledWith('basedata.material')
    expect(wrapper.text()).toContain('物料标签')
    expect(wrapper.find('[data-element="e1"]').exists()).toBe(true)
  })

  it('修改后保存：请求带版本号与版面，重新加载', async () => {
    const ctx = setup()
    const wrapper = await mountPage(ctx)
    await button(wrapper, t('common.action.save'))?.trigger('click')
    await flushPromises()
    expect(ctx.api.kernel.updatePrintTemplate).toHaveBeenCalledWith('p1', {
      version: 3,
      name: '物料标签',
      isDefault: true,
      layout: label.layout,
    })
    expect(ctx.api.kernel.listPrintTemplates).toHaveBeenCalledTimes(2)
  })

  it('新增模板：名称为空时不提交，显示字段错误', async () => {
    const ctx = setup([])
    const wrapper = await mountPage(ctx)
    await button(wrapper, t('common.action.save'))?.trigger('click')
    await flushPromises()
    await new Promise((resolve) => setTimeout(resolve, 150))
    expect(ctx.api.kernel.createPrintTemplate).not.toHaveBeenCalled()
    expect(wrapper.text()).toContain(t('validation.required'))
  })

  it('版面不合法时不提交（如条码没有内容）', async () => {
    const ctx = setup()
    ctx.api.kernel.getPrintTemplate.mockResolvedValueOnce({
      ...label,
      layout: { ...label.layout, elements: [{ ...label.layout.elements[0]!, text: '' }] },
    })
    const wrapper = await mountPage(ctx)
    await button(wrapper, t('common.action.save'))?.trigger('click')
    await flushPromises()
    expect(ctx.api.kernel.updatePrintTemplate).not.toHaveBeenCalled()
  })

  it('后端按路径返回的名称错误显示在名称上', async () => {
    const ctx = setup()
    ctx.api.kernel.updatePrintTemplate.mockRejectedValueOnce(
      problem({
        errors: [{ field: 'name', code: 'validation.required', messageKey: 'validation.required' }],
      }),
    )
    const wrapper = await mountPage(ctx)
    await button(wrapper, t('common.action.save'))?.trigger('click')
    await flushPromises()
    await new Promise((resolve) => setTimeout(resolve, 150))
    expect(wrapper.text()).toContain(t('validation.required'))
  })

  it('后端返回不带 layout 前缀的版面错误时，显示在对应元素上', async () => {
    const ctx = setup()
    ctx.api.kernel.updatePrintTemplate.mockRejectedValueOnce(
      problem({
        errors: [
          {
            field: 'elements[0].height',
            code: 'validation.min',
            messageKey: 'validation.min',
            args: { min: 9 },
          },
        ],
      }),
    )
    const wrapper = await mountPage(ctx)
    await wrapper.find('[data-element="e1"]').trigger('mousedown', { button: 0 })
    window.dispatchEvent(new MouseEvent('mouseup'))
    await button(wrapper, t('common.action.save'))?.trigger('click')
    await flushPromises()
    await new Promise((resolve) => setTimeout(resolve, 150))
    expect(wrapper.text()).toContain(t('validation.min', { min: 9 }))
  })

  it('慢的模板请求在用户又选了别的模板或新增后不覆盖草稿', async () => {
    const other: PrintTemplateDto = { ...label, id: 'p2', name: '路线卡', isDefault: false }
    const ctx = setup([label, other])
    const wrapper = await mountPage(ctx)
    let release: (value: PrintTemplateDto) => void = () => undefined
    ctx.api.kernel.getPrintTemplate.mockImplementationOnce(
      () => new Promise<PrintTemplateDto>((resolve) => (release = resolve)),
    )
    const items = wrapper.findAll('.el-menu-item')
    await items[1]?.trigger('click')
    await button(wrapper, t('ui.kernel.print_design.create'))?.trigger('click')
    release(other)
    await flushPromises()
    expect((wrapper.find('input[data-test="name"]').element as HTMLInputElement).value).toBe('')
  })

  it('保存期间用户新增了模板，保存完成后不覆盖新草稿', async () => {
    const ctx = setup()
    const wrapper = await mountPage(ctx)
    let release: (value: PrintTemplateDto) => void = () => undefined
    ctx.api.kernel.updatePrintTemplate.mockImplementationOnce(
      () => new Promise<PrintTemplateDto>((resolve) => (release = resolve)),
    )
    await button(wrapper, t('common.action.save'))?.trigger('click')
    await button(wrapper, t('ui.kernel.print_design.create'))?.trigger('click')
    await wrapper.find('input[data-test="name"]').setValue('新模板')
    release({ ...label, version: 4 })
    await flushPromises()
    expect((wrapper.find('input[data-test="name"]').element as HTMLInputElement).value).toBe(
      '新模板',
    )
  })

  it('保存期间继续编辑：保存完成后保留新编辑，并按已保存版本继续', async () => {
    const ctx = setup()
    const wrapper = await mountPage(ctx)
    let release: (value: PrintTemplateDto) => void = () => undefined
    ctx.api.kernel.updatePrintTemplate.mockImplementationOnce(
      () => new Promise<PrintTemplateDto>((resolve) => (release = resolve)),
    )
    await button(wrapper, t('common.action.save'))?.trigger('click')
    await wrapper.find('input[data-test="name"]').setValue('改名')
    release({ ...label, version: 4 })
    await flushPromises()
    expect((wrapper.find('input[data-test="name"]').element as HTMLInputElement).value).toBe('改名')
    await button(wrapper, t('common.action.save'))?.trigger('click')
    await flushPromises()
    expect(ctx.api.kernel.updatePrintTemplate).toHaveBeenLastCalledWith(
      'p1',
      expect.objectContaining({ name: '改名', version: 4 }),
    )
  })

  it('删除失败时不重新加载，保留当前草稿', async () => {
    const ctx = setup()
    ctx.api.kernel.deletePrintTemplate.mockRejectedValueOnce(problem({ status: 500 }))
    const wrapper = await mountPage(ctx)
    await wrapper.find('input[data-test="name"]').setValue('改过')
    await button(wrapper, t('common.action.delete'))?.trigger('click')
    await flushPromises()
    ;(
      [...document.body.querySelectorAll('.el-message-box button')].find(
        (b) => b.textContent?.trim() === t('common.action.delete'),
      ) as HTMLButtonElement
    ).click()
    await flushPromises()
    expect(ctx.api.kernel.listPrintTemplates).toHaveBeenCalledTimes(1)
    expect((wrapper.find('input[data-test="name"]').element as HTMLInputElement).value).toBe('改过')
  })

  it('预览：用当前版面请求 PDF 并在对话框里显示', async () => {
    const ctx = setup()
    const wrapper = await mountPage(ctx)
    await wrapper.find('[data-test="preview"]').trigger('click')
    await flushPromises()
    expect(ctx.api.kernel.previewPrintLayout).toHaveBeenCalledWith('basedata.material', {
      layout: label.layout,
    })
    expect(document.body.querySelector('iframe')?.getAttribute('src')).toBe('blob:preview')
  })

  it('删除模板要确认', async () => {
    const ctx = setup()
    const wrapper = await mountPage(ctx)
    await button(wrapper, t('common.action.delete'))?.trigger('click')
    await flushPromises()
    const confirm = [...document.body.querySelectorAll('.el-message-box button')].find(
      (b) => b.textContent?.trim() === t('common.action.delete'),
    ) as HTMLButtonElement
    confirm.click()
    await flushPromises()
    expect(ctx.api.kernel.deletePrintTemplate).toHaveBeenCalledWith('p1')
  })
})
