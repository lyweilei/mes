import { createAppI18n, type OpsApiClients } from '@mes/shared'
import { flushPromises, mount } from '@vue/test-utils'
import ElementPlus from 'element-plus'
import { afterEach, describe, expect, it, vi } from 'vitest'

import { API_CLIENTS } from '@/platform/context'

import ConfigPackageExportDialog from './ConfigPackageExportDialog.vue'

const i18n = createAppI18n()

function mountDialog(exportFn: ReturnType<typeof vi.fn>) {
  const tenants = {
    listTenants: vi.fn(() =>
      Promise.resolve({ items: [{ id: 't1', name: '企业甲' }], total: 1, page: 1, pageSize: 20 }),
    ),
    exportConfigPackage: exportFn,
  }
  const wrapper = mount(ConfigPackageExportDialog, {
    props: { modelValue: true },
    global: {
      plugins: [ElementPlus, i18n],
      provide: { [API_CLIENTS]: { tenants } as unknown as OpsApiClients },
    },
    attachTo: document.body,
  })
  return wrapper
}

function fill(wrapper: ReturnType<typeof mountDialog>) {
  const state = (
    wrapper.vm as unknown as {
      $: { setupState: { form: Record<string, string> } }
    }
  ).$.setupState
  Object.assign(state.form, { tenantId: 't1', code: 'mold', name: '模具行业' })
}

describe('ConfigPackageExportDialog', () => {
  afterEach(() => {
    vi.restoreAllMocks()
    document.body.innerHTML = ''
  })

  it('导出成功关闭对话框并通知', async () => {
    const wrapper = mountDialog(vi.fn(() => Promise.resolve({ id: 'p1' })))
    await flushPromises()
    fill(wrapper)
    ;(document.body.querySelector('.config-export__submit') as HTMLElement).click()
    await flushPromises()

    expect(wrapper.emitted('update:modelValue')?.at(-1)).toEqual([false])
    expect(wrapper.emitted('done')).toEqual([['p1', true]])
  })

  it('请求期间关闭并重开，迟到的成功不关闭新对话框', async () => {
    let resolveExport: (v: unknown) => void = () => {}
    const wrapper = mountDialog(vi.fn(() => new Promise((resolve) => (resolveExport = resolve))))
    await flushPromises()
    fill(wrapper)
    ;(document.body.querySelector('.config-export__submit') as HTMLElement).click()
    await flushPromises()

    await wrapper.setProps({ modelValue: false })
    await wrapper.setProps({ modelValue: true })
    await flushPromises()
    resolveExport({ id: 'p1' })
    await flushPromises()

    expect(wrapper.emitted('update:modelValue')).toBeUndefined()
    expect(wrapper.emitted('done')).toEqual([['p1', false]])
  })

  it('连续选择文件时，较早的读取晚完成也不覆盖后选的文件', async () => {
    const wrapper = mountDialog(vi.fn())
    await flushPromises()
    ;(wrapper.vm as unknown as { $: { setupState: { mode: string } } }).$.setupState.mode = 'upload'
    await flushPromises()
    const input = document.body.querySelector('.config-export__file') as HTMLInputElement

    let resolveA: (v: string) => void = () => {}
    const fileA = { name: 'a.json', text: () => new Promise<string>((r) => (resolveA = r)) }
    const fileB = { name: 'b.json', text: () => Promise.resolve('{"who":"b"}') }
    const pick = async (file: unknown) => {
      Object.defineProperty(input, 'files', { value: [file], configurable: true })
      input.dispatchEvent(new Event('change'))
      await flushPromises()
    }
    await pick(fileA)
    await pick(fileB)
    resolveA('{"who":"a"}')
    await flushPromises()

    const state = (
      wrapper.vm as unknown as { $: { setupState: { uploaded: Record<string, unknown> | null } } }
    ).$.setupState
    expect(state.uploaded).toEqual({ who: 'b' })
  })
})
