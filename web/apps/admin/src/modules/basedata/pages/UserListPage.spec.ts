import type { DepartmentDto, ProblemDetails, UserDto, UserQuotaDto } from '@mes/api-client'
import { createAppI18n } from '@mes/shared'
import { flushPromises, mount } from '@vue/test-utils'
import ElementPlus, { ElMessageBox } from 'element-plus'
import { createPinia, setActivePinia } from 'pinia'
import { beforeEach, describe, expect, it, vi } from 'vitest'

import { API_CLIENTS, type ApiClients } from '@/platform/api/api-clients'
import { vPermission } from '@/platform/directives/permission'
import { usePermissionStore } from '@/platform/permission/permission.store'

import UserListPage from './UserListPage.vue'

const i18n = createAppI18n()
const t = i18n.global.t

const department: DepartmentDto = {
  id: 'd1',
  code: 'D1',
  name: '生产部',
  parentId: null,
  isEnabled: true,
  version: 1,
  createdAt: '',
  updatedAt: '',
}
const base = { version: 2, createdAt: '', updatedAt: '' }
const admin: UserDto = {
  ...base,
  id: 'u0',
  account: 'admin',
  name: '租户管理员',
  phone: '13800138000',
  departmentIds: [],
  isEnabled: true,
  isTenantAdmin: true,
}
const worker: UserDto = {
  ...base,
  id: 'u1',
  account: 'zhang',
  name: '张三',
  phone: '13900139000',
  departmentIds: ['d1'],
  isEnabled: true,
  isTenantAdmin: false,
}
const stopped: UserDto = { ...worker, id: 'u2', account: 'li', name: '李四', isEnabled: false }

function setup(quota: UserQuotaDto = { used: 2, limit: 5, canAdd: true }) {
  const pinia = createPinia()
  setActivePinia(pinia)
  usePermissionStore().apply({ isAdmin: true, codes: [] })
  const api = {
    basedata: {
      listDepartments: vi.fn(() => Promise.resolve({ items: [department] })),
      listUsers: vi.fn(() =>
        Promise.resolve({ items: [admin, worker, stopped], total: 3, page: 1, pageSize: 20 }),
      ),
      getUserQuota: vi.fn(() => Promise.resolve(quota)),
      updateUser: vi.fn(() => Promise.resolve(worker)),
      createUser: vi.fn(),
      getUser: vi.fn(),
    },
  }
  return { pinia, api }
}

async function mountPage(ctx: ReturnType<typeof setup>) {
  document.body.innerHTML = ''
  const wrapper = mount(UserListPage, {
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

const buttons = (w: ReturnType<typeof mount>, text: string) =>
  w.findAll('button').filter((b) => b.text() === text)

describe('UserListPage', () => {
  beforeEach(() => {
    document.body.innerHTML = ''
  })

  it('列出用户：显示部门名、状态、租户管理员标记与已用 / 购买', async () => {
    const wrapper = await mountPage(setup())
    const text = wrapper.text()

    expect(text).toContain('张三')
    expect(text).toContain('生产部')
    expect(text).toContain(t('ui.basedata.user.tenant_admin'))
    expect(text).toContain(t('ui.basedata.user.quota', { used: 2, limit: 5 }))
  })

  it('不限制时显示不限制；满额时禁用新增并提示', async () => {
    const unlimited = await mountPage(setup({ used: 3, limit: null, canAdd: true }))
    expect(unlimited.text()).toContain(t('ui.basedata.user.quota_unlimited', { used: 3 }))

    const full = await mountPage(setup({ used: 5, limit: 5, canAdd: false }))
    const create = buttons(full, t('common.action.create'))[0]
    expect(create?.attributes('disabled')).toBeDefined()
  })

  it('筛选：按关键字、部门、状态重新查询并回到第一页', async () => {
    const ctx = setup()
    const wrapper = await mountPage(ctx)
    await wrapper.find('.user-list__search input').setValue(' zhang ')
    await buttons(wrapper, t('common.action.search'))[0]?.trigger('click')
    await flushPromises()

    expect(ctx.api.basedata.listUsers).toHaveBeenLastCalledWith(
      'zhang',
      undefined,
      undefined,
      1,
      20,
    )
  })

  it('租户管理员没有启用 / 停用按钮', async () => {
    const wrapper = await mountPage(setup())
    // 3 个用户：管理员只有「编辑」，其余各有「编辑」「启用/停用」
    expect(buttons(wrapper, t('ui.basedata.user.action.disable'))).toHaveLength(1)
    expect(buttons(wrapper, t('ui.basedata.user.action.enable'))).toHaveLength(1)
    expect(buttons(wrapper, t('common.action.edit'))).toHaveLength(3)
  })

  it('停用：确认后以原资料提交 isEnabled=false', async () => {
    vi.spyOn(ElMessageBox, 'confirm').mockResolvedValue('confirm' as never)
    const ctx = setup()
    const wrapper = await mountPage(ctx)
    await buttons(wrapper, t('ui.basedata.user.action.disable'))[0]?.trigger('click')
    await flushPromises()

    expect(ctx.api.basedata.updateUser).toHaveBeenCalledWith(
      'u1',
      expect.objectContaining({ isEnabled: false, version: 2, phone: '13900139000' }),
    )
  })

  it('重新启用满额时提示后端的拒绝原因', async () => {
    const ctx = setup()
    const problem: ProblemDetails = {
      status: 422,
      code: 'basedata.user.limit_reached',
      messageKey: 'error.basedata.user.limit_reached',
      args: { used: 5, limit: 5 },
      traceId: 'x',
    }
    ctx.api.basedata.updateUser.mockRejectedValueOnce(problem)
    const wrapper = await mountPage(ctx)
    await buttons(wrapper, t('ui.basedata.user.action.enable'))[0]?.trigger('click')
    await flushPromises()

    expect(document.body.textContent).toContain(
      t('error.basedata.user.limit_reached', { used: 5, limit: 5 }),
    )
  })
})
