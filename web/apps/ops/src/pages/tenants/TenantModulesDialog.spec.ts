import type { TenantDto } from '@mes/api-client'
import { createAppI18n, type OpsApiClients } from '@mes/shared'
import { flushPromises, mount } from '@vue/test-utils'
import ElementPlus from 'element-plus'
import { afterEach, describe, expect, it, vi } from 'vitest'

import { API_CLIENTS } from '@/platform/context'

import TenantModulesDialog from './TenantModulesDialog.vue'

const i18n = createAppI18n()

const tenant = { id: 't1', userLimit: 10, modules: ['basedata'] } as unknown as TenantDto
const available = [
  { code: 'basedata', required: true },
  { code: 'production', required: false },
]

function mountDialog(clients: Record<string, unknown>) {
  return mount(TenantModulesDialog, {
    props: { modelValue: false, tenant },
    global: {
      plugins: [ElementPlus, i18n],
      provide: { [API_CLIENTS]: { tenants: clients } as unknown as OpsApiClients },
    },
    attachTo: document.body,
  })
}

describe('TenantModulesDialog', () => {
  afterEach(() => {
    document.body.innerHTML = ''
  })

  it('勾选新模块后整体提交，必选模块保留并回传租户', async () => {
    const saved = { ...tenant, modules: ['basedata', 'production'] } as TenantDto
    const updateTenantModules = vi.fn().mockResolvedValue(saved)
    const wrapper = mountDialog({
      listAvailableModules: vi.fn().mockResolvedValue(available),
      updateTenantModules,
    })
    await wrapper.setProps({ modelValue: true })
    await flushPromises()

    const boxes = document.body.querySelectorAll<HTMLInputElement>('.el-checkbox__original')
    expect(boxes[0]?.disabled).toBe(true)
    boxes[1]!.click()
    await flushPromises()
    document.body.querySelector<HTMLButtonElement>('.tenant-modules__submit')!.click()
    await flushPromises()

    expect(updateTenantModules).toHaveBeenCalledWith('t1', {
      modules: ['basedata', 'production'],
    })
    expect(wrapper.emitted('saved')?.[0]).toEqual([saved])
  })

  it('模块清单加载失败时提示重试，且不能提交', async () => {
    const updateTenantModules = vi.fn()
    const wrapper = mountDialog({
      listAvailableModules: vi.fn().mockRejectedValue(new Error('x')),
      updateTenantModules,
    })
    await wrapper.setProps({ modelValue: true })
    await flushPromises()

    expect(document.body.textContent).toContain('模块清单加载失败')
    document.body.querySelector<HTMLButtonElement>('.tenant-modules__submit')!.click()
    await flushPromises()
    expect(updateTenantModules).not.toHaveBeenCalled()
  })

  it('重新加载模块清单不会丢掉加载期间已做的勾选', async () => {
    let resolveList: (v: typeof available) => void = () => {}
    const listAvailableModules = vi
      .fn()
      .mockResolvedValueOnce(available)
      .mockImplementationOnce(() => new Promise((r) => (resolveList = r)))
    const updateTenantModules = vi.fn().mockResolvedValue(tenant)
    const wrapper = mountDialog({ listAvailableModules, updateTenantModules })
    await wrapper.setProps({ modelValue: true })
    await flushPromises()
    await wrapper.setProps({ modelValue: false })
    await wrapper.setProps({ modelValue: true })
    await flushPromises()

    document.body.querySelectorAll<HTMLInputElement>('.el-checkbox__original')[1]!.click()
    await flushPromises()
    resolveList(available)
    await flushPromises()
    document.body.querySelector<HTMLButtonElement>('.tenant-modules__submit')!.click()
    await flushPromises()

    expect(updateTenantModules).toHaveBeenCalledWith('t1', {
      modules: ['basedata', 'production'],
    })
  })
})
