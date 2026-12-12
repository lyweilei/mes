import type { UnitDto } from '@mes/api-client'
import { createAppI18n } from '@mes/shared'
import { flushPromises, mount } from '@vue/test-utils'
import ElementPlus from 'element-plus'
import { createPinia, setActivePinia } from 'pinia'
import { afterEach, describe, expect, it, vi } from 'vitest'

import { API_CLIENTS, type ApiClients } from '@/platform/api/api-clients'
import { vPermission } from '@/platform/directives/permission'
import { usePermissionStore } from '@/platform/permission/permission.store'

import UnitListPage from './UnitListPage.vue'

const i18n = createAppI18n()
const t = i18n.global.t

const unit: UnitDto = {
  id: 'u1',
  code: 'PCS',
  name: '件',
  scale: 0,
  rounding: 'half_up',
  isEnabled: true,
  version: 2,
  createdAt: '',
  updatedAt: '',
}

function setup() {
  const pinia = createPinia()
  setActivePinia(pinia)
  usePermissionStore().apply({ isAdmin: true, codes: [] })
  const api = {
    basedata: {
      listUnits: vi.fn(() => Promise.resolve({ items: [unit] })),
      createUnit: vi.fn(() => Promise.resolve(unit)),
      updateUnit: vi.fn(() => Promise.resolve(unit)),
      deleteUnit: vi.fn(() => Promise.resolve()),
      getUnit: vi.fn(() => Promise.resolve(unit)),
    },
  }
  const wrapper = mount(UnitListPage, {
    global: {
      plugins: [ElementPlus, i18n, pinia],
      directives: { permission: vPermission },
      provide: { [API_CLIENTS]: api as unknown as ApiClients },
    },
    attachTo: document.body,
  })
  return { api, wrapper }
}

const settle = async () => {
  await flushPromises()
  await new Promise((resolve) => setTimeout(resolve, 150))
  await flushPromises()
}

const button = (text: string) =>
  [...document.body.querySelectorAll('button')].find((b) => b.textContent?.trim() === text)

afterEach(() => {
  document.body.innerHTML = ''
})

describe('UnitListPage', () => {
  it('列出单位，取舍规则显示名称', async () => {
    const { wrapper } = setup()
    await settle()
    expect(wrapper.text()).toContain('PCS')
    expect(wrapper.text()).toContain(t('enum.kernel.rounding.half_up'))
  })

  it('新增：编码、名称必填，通过后提交', async () => {
    const { api } = setup()
    await settle()
    button(t('common.action.create'))!.click()
    await settle()
    button(t('common.action.save'))!.click()
    await settle()
    expect(api.basedata.createUnit).not.toHaveBeenCalled()
    const inputs = document.body.querySelectorAll<HTMLInputElement>('.el-dialog input')
    inputs[0]!.value = 'KG'
    inputs[0]!.dispatchEvent(new Event('input'))
    inputs[1]!.value = '千克'
    inputs[1]!.dispatchEvent(new Event('input'))
    await flushPromises()
    button(t('common.action.save'))!.click()
    await settle()
    expect(api.basedata.createUnit).toHaveBeenCalledWith({
      code: 'KG',
      name: '千克',
      scale: 2,
      rounding: 'half_up',
      isEnabled: true,
      version: null,
    })
  })

  it('修改带版本号且不再提交编码', async () => {
    const { api } = setup()
    await settle()
    button(t('common.action.edit'))!.click()
    await settle()
    button(t('common.action.save'))!.click()
    await settle()
    expect(api.basedata.updateUnit).toHaveBeenCalledWith('u1', {
      name: '件',
      scale: 0,
      rounding: 'half_up',
      isEnabled: true,
      version: 2,
    })
  })

  it('删除确认后调用接口并刷新', async () => {
    const { api } = setup()
    await settle()
    button(t('common.action.delete'))!.click()
    await settle()
    const confirm = [...document.body.querySelectorAll('.el-message-box button')].find(
      (b) => b.textContent?.trim() === t('common.action.delete'),
    ) as HTMLButtonElement
    confirm.click()
    await settle()
    expect(api.basedata.deleteUnit).toHaveBeenCalledWith('u1')
    expect(api.basedata.listUnits).toHaveBeenCalledTimes(2)
  })
})
