import type { NumberingObjectDto, ProblemDetails } from '@mes/api-client'
import { createAppI18n } from '@mes/shared'
import { flushPromises, mount } from '@vue/test-utils'
import ElementPlus from 'element-plus'
import { createPinia, setActivePinia } from 'pinia'
import { beforeEach, describe, expect, it, vi } from 'vitest'

import { API_CLIENTS, type ApiClients } from '@/platform/api/api-clients'
import { vPermission } from '@/platform/directives/permission'
import { usePermissionStore } from '@/platform/permission/permission.store'

import NumberingRulePage from './NumberingRulePage.vue'

const i18n = createAppI18n()
const t = i18n.global.t

const material: NumberingObjectDto = {
  objectCode: 'basedata.material',
  nameKey: 'numbering.basedata.material',
  categoryKeys: ['category'],
  mode: 'auto',
  isConfigured: true,
  version: 4,
  segments: [
    { kind: 'prefix', text: 'M-' },
    { kind: 'category', categoryKey: 'category' },
    { kind: 'serial', length: 4, start: 1, reset: 'never' },
  ],
}
const category: NumberingObjectDto = {
  objectCode: 'basedata.material_category',
  nameKey: 'numbering.basedata.material_category',
  categoryKeys: [],
  mode: 'manual',
  isConfigured: false,
  segments: [],
}

function setup(permissions: string[] = ['kernel.numbering.manage']) {
  const pinia = createPinia()
  setActivePinia(pinia)
  usePermissionStore().apply({ isAdmin: false, codes: permissions })
  const api = {
    kernel: {
      listNumberingObjects: vi.fn(() => Promise.resolve([material, category])),
      previewNumbering: vi.fn(() => Promise.resolve({ code: 'M-A0001' })),
      saveNumberingRule: vi.fn(() => Promise.resolve({ ...material, version: 5 })),
    },
  }
  return { pinia, api }
}

async function mountPage(ctx: ReturnType<typeof setup>) {
  document.body.innerHTML = ''
  const wrapper = mount(NumberingRulePage, {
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

const button = (wrapper: ReturnType<typeof mount>, text: string) =>
  wrapper.findAll('button').find((b) => b.text() === text)

describe('NumberingRulePage', () => {
  beforeEach(() => {
    document.body.innerHTML = ''
  })

  it('列出可配置对象，默认选中第一个并显示其分段与编码方式', async () => {
    const wrapper = await mountPage(setup())
    const text = wrapper.text()

    expect(text).toContain(t('numbering.basedata.material'))
    // 未配置的对象带「未配置」标记
    expect(text).toContain(t('ui.kernel.numbering.not_configured'))
    expect(text).toContain(t('enum.kernel.numbering_segment.prefix'))
    expect(text).toContain(t('enum.kernel.numbering_segment.serial'))
    const checked = wrapper.find('.el-radio.is-checked')
    expect(checked.text()).toBe(t('enum.kernel.numbering_mode.auto'))
  })

  it('预览：带当前草稿与分类取值，显示返回的编码', async () => {
    const ctx = setup()
    const wrapper = await mountPage(ctx)
    await wrapper.find('.numbering-page__category input').setValue('A')
    await button(wrapper, t('ui.kernel.numbering.preview'))?.trigger('click')
    await flushPromises()

    expect(ctx.api.kernel.previewNumbering).toHaveBeenCalledWith(
      'basedata.material',
      expect.objectContaining({ categories: { category: 'A' } }),
    )
    expect(wrapper.find('.numbering-page__code').text()).toBe('M-A0001')
  })

  it('保存：带回版本号，成功后更新为新版本', async () => {
    const ctx = setup()
    const wrapper = await mountPage(ctx)
    await button(wrapper, t('common.action.save'))?.trigger('click')
    await flushPromises()

    expect(ctx.api.kernel.saveNumberingRule).toHaveBeenCalledWith(
      'basedata.material',
      expect.objectContaining({ mode: 'auto', version: 4 }),
    )
    await button(wrapper, t('common.action.save'))?.trigger('click')
    await flushPromises()
    expect(ctx.api.kernel.saveNumberingRule).toHaveBeenLastCalledWith(
      'basedata.material',
      expect.objectContaining({ version: 5 }),
    )
  })

  it('未配置的对象以一个流水段为起点，首次保存不带版本', async () => {
    const ctx = setup()
    const wrapper = await mountPage(ctx)
    await wrapper.findAll('.el-menu-item')[1]?.trigger('click')
    await button(wrapper, t('common.action.save'))?.trigger('click')
    await flushPromises()

    expect(ctx.api.kernel.saveNumberingRule).toHaveBeenCalledWith(
      'basedata.material_category',
      expect.objectContaining({
        mode: 'manual',
        version: null,
        segments: [{ kind: 'serial', length: 4, start: 1, reset: 'never' }],
      }),
    )
  })

  it('本地校验不通过时不发请求', async () => {
    const ctx = setup()
    const wrapper = await mountPage(ctx)
    // 删掉流水段
    const removes = wrapper
      .findAll('.numbering-segments__actions button')
      .filter((b) => b.text() === t('common.action.delete'))
    await removes[2]?.trigger('click')
    await button(wrapper, t('common.action.save'))?.trigger('click')
    await flushPromises()

    expect(ctx.api.kernel.saveNumberingRule).not.toHaveBeenCalled()
  })

  it('保存按钮需要管理权限', async () => {
    const wrapper = await mountPage(setup(['kernel.numbering.view']))
    const save = button(wrapper, t('common.action.save'))
    expect((save?.element as HTMLElement).style.display).toBe('none')
  })

  it('版本冲突：提示后可重新加载', async () => {
    const ctx = setup()
    const conflict: ProblemDetails = {
      status: 409,
      code: 'common.concurrency.conflict',
      messageKey: 'error.common.concurrency.conflict',
      traceId: 'x',
    }
    ctx.api.kernel.saveNumberingRule.mockRejectedValueOnce(conflict)
    const wrapper = await mountPage(ctx)
    await button(wrapper, t('common.action.save'))?.trigger('click')
    await flushPromises()
    const confirm = [
      ...document.body.querySelectorAll<HTMLButtonElement>('.el-message-box button'),
    ].find((b) => b.textContent?.trim() === t('common.action.reload'))
    confirm?.click()
    await flushPromises()

    expect(ctx.api.kernel.listNumberingObjects).toHaveBeenCalledTimes(2)
  })
})
