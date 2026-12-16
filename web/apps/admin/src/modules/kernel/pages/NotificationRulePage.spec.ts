import type { NotificationRuleDto } from '@mes/api-client'
import { createAppI18n } from '@mes/shared'
import { flushPromises, mount } from '@vue/test-utils'
import ElementPlus from 'element-plus'
import { createPinia, setActivePinia } from 'pinia'
import { beforeEach, describe, expect, it, vi } from 'vitest'

import { vPermission } from '@/platform/directives/permission'
import { API_CLIENTS, type ApiClients } from '@/platform/api/api-clients'

import NotificationRulePage from './NotificationRulePage.vue'

const i18n = createAppI18n()

const bomRule: NotificationRuleDto = {
  eventCode: 'basedata.bom_submitted',
  nameKey: 'notification.basedata.bom_submitted',
  hasOwner: true,
  isEnabled: true,
  isConfigured: true,
  version: 2,
  recipients: [{ kind: 'role', roleId: 'r1' }, { kind: 'user', userId: 'u1' }, { kind: 'owner' }],
}
const plainRule: NotificationRuleDto = {
  eventCode: 'basedata.plain',
  nameKey: 'notification.basedata.plain',
  hasOwner: false,
  isEnabled: true,
  isConfigured: false,
  recipients: [],
}

function setup(rules: NotificationRuleDto[] = [bomRule, plainRule]) {
  const pinia = createPinia()
  setActivePinia(pinia)
  const api = {
    kernel: {
      listNotificationRules: vi.fn(() => Promise.resolve(rules)),
      saveNotificationRule: vi.fn((code: string) =>
        Promise.resolve({ ...rules.find((r) => r.eventCode === code)!, version: 3 }),
      ),
      listRoles: vi.fn(() => Promise.resolve([{ id: 'r1', name: '采购员', isPreset: false }])),
    },
    basedata: {
      lookupUsers: vi.fn(() =>
        Promise.resolve({ items: [{ id: 'u1', label: '张三' }], total: 1, page: 1, pageSize: 50 }),
      ),
      getUserNames: vi.fn((ids: string[]) =>
        Promise.resolve({ items: ids.map((id) => ({ id, name: '张三' })) }),
      ),
    },
  }
  return { pinia, api }
}

async function mountPage(ctx: ReturnType<typeof setup>) {
  document.body.innerHTML = ''
  const wrapper = mount(NotificationRulePage, {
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

describe('NotificationRulePage', () => {
  beforeEach(() => document.body.replaceChildren())

  it('列出事件，未保存过的标为默认规则', async () => {
    const wrapper = await mountPage(setup())
    expect(wrapper.text()).toContain('basedata.bom_submitted')
    expect(wrapper.text()).toContain('默认规则')
  })

  it('显示所选事件的接收人：角色、用户姓名与负责人', async () => {
    const wrapper = await mountPage(setup())
    expect(wrapper.find('[data-field="roles"]').text()).toContain('采购员')
    expect(wrapper.find('[data-field="users"]').text()).toContain('张三')
    expect(wrapper.find('[data-field="owner"]').exists()).toBe(true)
  })

  it('事件没有负责人时不显示负责人选项，也没有接收人时给出提示', async () => {
    const wrapper = await mountPage(setup())
    const items = wrapper.findAll('.el-menu-item')
    await items[1]!.trigger('click')
    await flushPromises()
    expect(wrapper.find('[data-field="owner"]').exists()).toBe(false)
    expect(wrapper.find('[data-field="no_recipient"]').exists()).toBe(true)
  })

  it('保存时带回 version 与接收人', async () => {
    const ctx = setup()
    const wrapper = await mountPage(ctx)
    await wrapper.find('[data-action="save"]').trigger('click')
    await flushPromises()
    expect(ctx.api.kernel.saveNotificationRule).toHaveBeenCalledWith('basedata.bom_submitted', {
      isEnabled: true,
      version: 2,
      recipients: [
        { kind: 'role', roleId: 'r1' },
        { kind: 'user', userId: 'u1' },
        { kind: 'owner' },
      ],
    })
  })

  it('没有用户 / 角色候选（缺权限）时仍保留已有接收人', async () => {
    const ctx = setup()
    ctx.api.kernel.listRoles.mockRejectedValueOnce(new Error('403'))
    ctx.api.basedata.lookupUsers.mockRejectedValueOnce(new Error('403'))
    const wrapper = await mountPage(ctx)
    await wrapper.find('[data-action="save"]').trigger('click')
    await flushPromises()
    const [, request] = ctx.api.kernel.saveNotificationRule.mock.calls[0] as unknown as [
      string,
      { recipients: unknown[] },
    ]
    expect(request.recipients).toHaveLength(3)
  })

  it('用户候选走只要登录的 lookup 接口', async () => {
    const ctx = setup()
    await mountPage(ctx)
    expect(ctx.api.basedata.lookupUsers).toHaveBeenCalledWith(undefined, 1, 50)
  })

  it('保存期间表单禁用，响应回来后才恢复', async () => {
    const ctx = setup()
    let finish: (value: NotificationRuleDto) => void = () => {}
    ctx.api.kernel.saveNotificationRule.mockImplementationOnce(
      () =>
        new Promise<NotificationRuleDto>((resolve) => (finish = resolve)) as Promise<
          NotificationRuleDto & { version: number }
        >,
    )
    const wrapper = await mountPage(ctx)
    await wrapper.find('[data-action="save"]').trigger('click')
    await flushPromises()
    expect(wrapper.find('[data-field="enabled"] input').attributes('disabled')).toBeDefined()
    finish({ ...bomRule, version: 3 })
    await flushPromises()
    expect(wrapper.find('[data-field="enabled"] input').attributes('disabled')).toBeUndefined()
  })

  it('没有可配置事件时显示空状态', async () => {
    const wrapper = await mountPage(setup([]))
    expect(wrapper.text()).toContain('暂无可配置通知规则的事件')
  })
})
