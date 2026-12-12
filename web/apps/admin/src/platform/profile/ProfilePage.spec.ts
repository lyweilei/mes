import type { SessionInfo } from '@mes/api-client'
import { createAppI18n } from '@mes/shared'
import { flushPromises, mount } from '@vue/test-utils'
import ElementPlus from 'element-plus'
import { createPinia, setActivePinia } from 'pinia'
import { afterEach, describe, expect, it, vi } from 'vitest'

import { API_CLIENTS, type ApiClients } from '@/platform/api/api-clients'
import { useShellStore } from '@/platform/layout/shell.store'

import ProfilePage from './ProfilePage.vue'

const i18n = createAppI18n()
const t = i18n.global.t

const session = (id: string, isCurrent: boolean): SessionInfo => ({
  id,
  createdAt: '2026-12-10T08:00:00Z',
  lastActiveAt: '2026-12-12T08:00:00Z',
  expiresAt: '2026-12-17T08:00:00Z',
  deviceId: 'd',
  ipAddress: isCurrent ? '10.0.0.1' : '10.0.0.2',
  userAgent: isCurrent
    ? 'Mozilla/5.0 (Windows NT 10.0) AppleWebKit/537.36 Chrome/120.0 Safari/537.36'
    : null,
  isCurrent,
})

function setup(sessions = [session('s1', true), session('s2', false)]) {
  const pinia = createPinia()
  setActivePinia(pinia)
  useShellStore().user = { userId: 'u', tenantId: 't', phone: '13800138000' }
  const api = {
    auth: {
      listSessions: vi.fn(() => Promise.resolve(sessions)),
      revokeSession: vi.fn(() => Promise.resolve()),
      revokeOtherSessions: vi.fn(() => Promise.resolve({ count: 1 })),
    },
  }
  const wrapper = mount(ProfilePage, {
    global: {
      plugins: [ElementPlus, i18n, pinia],
      provide: { [API_CLIENTS]: api as unknown as ApiClients },
    },
    attachTo: document.body,
  })
  return { api, wrapper }
}

const settle = async () => {
  await flushPromises()
  await new Promise((resolve) => setTimeout(resolve, 100))
  await flushPromises()
}

const bodyButton = (text: string) =>
  [...document.body.querySelectorAll('button')].find((b) => b.textContent?.trim() === text)

async function confirmBox() {
  const ok = document.body.querySelector<HTMLButtonElement>(
    '.el-message-box__btns .el-button--primary',
  )
  ok!.click()
  await settle()
}

afterEach(() => {
  document.body.innerHTML = ''
})

describe('ProfilePage', () => {
  it('显示打码手机号与会话，当前设备有标记且不能下线', async () => {
    const { wrapper } = setup()
    await settle()
    expect(wrapper.text()).toContain('138****8000')
    expect(wrapper.text()).toContain('Chrome · Windows')
    expect(wrapper.text()).toContain(t('ui.auth.profile.session.unknown_device'))
    expect(wrapper.text()).toContain(t('ui.auth.profile.session.current'))
    // 两行里只有非当前会话有「下线」
    expect(
      [...document.body.querySelectorAll('.el-table__body button')].filter(
        (b) => b.textContent?.trim() === t('ui.auth.profile.session.revoke'),
      ),
    ).toHaveLength(1)
  })

  it('下线单个会话：确认后调用并刷新', async () => {
    const { api } = setup()
    await settle()
    document.body.querySelector<HTMLButtonElement>('.el-table__body .el-button--danger')!.click()
    await settle()
    await confirmBox()
    expect(api.auth.revokeSession).toHaveBeenCalledWith('s2')
    expect(api.auth.listSessions).toHaveBeenCalledTimes(2)
  })

  it('下线其他全部；没有其他会话时按钮禁用', async () => {
    const { api } = setup()
    await settle()
    bodyButton(t('ui.auth.profile.session.revoke_others'))!.click()
    await settle()
    await confirmBox()
    expect(api.auth.revokeOtherSessions).toHaveBeenCalled()

    document.body.innerHTML = ''
    setup([session('s1', true)])
    await settle()
    expect(bodyButton(t('ui.auth.profile.session.revoke_others'))!.hasAttribute('disabled')).toBe(
      true,
    )
  })

  it('加载失败显示重试', async () => {
    const pinia = createPinia()
    setActivePinia(pinia)
    const api = { auth: { listSessions: vi.fn(() => Promise.reject(new TypeError('x'))) } }
    const wrapper = mount(ProfilePage, {
      global: {
        plugins: [ElementPlus, i18n, pinia],
        provide: { [API_CLIENTS]: api as unknown as ApiClients },
      },
    })
    await settle()
    expect(wrapper.text()).toContain(t('ui.auth.profile.session.load_failed'))
  })
})
