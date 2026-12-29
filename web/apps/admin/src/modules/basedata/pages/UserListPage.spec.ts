import listSample from '@contracts/material.list.json'
import type { ProblemDetails, UserQuotaDto } from '@mes/api-client'
import { createAppI18n, type ListSchema, type RecordData } from '@mes/shared'
import { flushPromises, mount } from '@vue/test-utils'
import ElementPlus, { ElMessageBox } from 'element-plus'
import { createPinia, setActivePinia } from 'pinia'
import { afterEach, describe, expect, it, vi } from 'vitest'
import * as VxeTable from 'vxe-table'

import { API_CLIENTS, type ApiClients } from '@/platform/api/api-clients'
import { vPermission } from '@/platform/directives/permission'
import { usePermissionStore } from '@/platform/permission/permission.store'

import UserListPage from './UserListPage.vue'

const i18n = createAppI18n()
const t = i18n.global.t
const schema = listSample as unknown as ListSchema

const record = (
  id: string,
  account: string,
  name: string,
  status: string,
  isTenantAdmin = false,
): RecordData => ({
  id,
  version: 2,
  values: { account, name, phone: '13900139000', departmentIds: ['d1'], status, isTenantAdmin },
})
const admin = record('u0', 'admin', '租户管理员', 'active', true)
const worker = record('u1', 'zhang', '张三', 'active')
const stopped = record('u2', 'li', '李四', 'disabled')

const settle = async () => {
  await flushPromises()
  await new Promise((resolve) => setTimeout(resolve, 100))
  await flushPromises()
}

afterEach(() => {
  document.body.innerHTML = ''
  vi.restoreAllMocks()
})

function setup(quota: UserQuotaDto = { used: 2, limit: 5, canAdd: true }) {
  const pinia = createPinia()
  setActivePinia(pinia)
  usePermissionStore().apply({ isAdmin: true, codes: [] })
  const api = {
    kernel: {
      getListSchema: vi.fn(() => Promise.resolve(schema)),
      listListViews: vi.fn(() => Promise.resolve([])),
    },
    basedata: {
      queryUsers: vi.fn(() =>
        Promise.resolve({ items: [admin, worker, stopped], total: 3, page: 1, pageSize: 20 }),
      ),
      getUserQuota: vi.fn(() => Promise.resolve(quota)),
      getUser: vi.fn(() => Promise.resolve({ ...worker, version: 7 })),
      updateUser: vi.fn(() => Promise.resolve(worker)),
      createUser: vi.fn(),
      exportUsers: vi.fn(),
    },
  }
  return { pinia, api }
}

async function mountPage(ctx: ReturnType<typeof setup>) {
  const wrapper = mount(UserListPage, {
    global: {
      plugins: [ElementPlus, VxeTable, i18n, ctx.pinia],
      directives: { permission: vPermission },
      provide: { [API_CLIENTS]: ctx.api as unknown as ApiClients },
    },
    attachTo: document.body,
  })
  await settle()
  return wrapper
}

const buttons = (text: string) =>
  [...document.body.querySelectorAll('button')].filter((b) => b.textContent?.trim() === text)

describe('UserListPage', () => {
  it('列表来自用户记录接口，并显示已用 / 购买', async () => {
    const ctx = setup()
    await mountPage(ctx)

    expect(ctx.api.kernel.getListSchema).toHaveBeenCalledWith('basedata.user')
    expect(ctx.api.basedata.queryUsers).toHaveBeenCalled()
    expect(document.body.textContent).toContain(t('ui.basedata.user.quota', { used: 2, limit: 5 }))
  })

  it('不限制时显示不限制；满额时禁用新增并提示', async () => {
    await mountPage(setup({ used: 3, limit: null, canAdd: true }))
    expect(document.body.textContent).toContain(t('ui.basedata.user.quota_unlimited', { used: 3 }))
    document.body.innerHTML = ''

    await mountPage(setup({ used: 5, limit: 5, canAdd: false }))
    expect(buttons(t('ui.basedata.user.create'))[0]?.disabled).toBe(true)
    expect(document.body.textContent).toContain(t('ui.basedata.user.quota_full'))
  })

  it('工具栏有导入入口（用户导入，需新增权限）', async () => {
    await mountPage(setup())

    expect(buttons(t('ui.kernel.import.wizard.entry'))).toHaveLength(1)
  })

  it('用户不能删除；租户管理员没有启用 / 停用按钮', async () => {
    await mountPage(setup())

    expect(buttons(t('common.action.delete'))).toHaveLength(0)
    expect(buttons(t('ui.basedata.user.action.disable'))).toHaveLength(1)
    expect(buttons(t('ui.basedata.user.action.enable'))).toHaveLength(1)
    expect(buttons(t('ui.basedata.user.action.change_phone'))).toHaveLength(3)
  })

  it('换绑：打开前重读最新资料，带最新版本与当前手机号', async () => {
    const ctx = setup()
    await mountPage(ctx)
    buttons(t('ui.basedata.user.action.change_phone'))[1]?.click()
    await settle()

    expect(ctx.api.basedata.getUser).toHaveBeenCalledWith('u1')
    expect(document.body.textContent).toContain('13900139000')
  })

  it('停用：确认后重读最新资料，只改状态并带最新版本提交', async () => {
    vi.spyOn(ElMessageBox, 'confirm').mockResolvedValue('confirm' as never)
    const ctx = setup()
    await mountPage(ctx)
    buttons(t('ui.basedata.user.action.disable'))[0]?.click()
    await settle()

    expect(ctx.api.basedata.getUser).toHaveBeenCalledWith('u1')
    expect(ctx.api.basedata.updateUser).toHaveBeenCalledWith('u1', {
      values: {
        account: 'zhang',
        name: '张三',
        phone: '13900139000',
        departmentIds: ['d1'],
        status: 'disabled',
      },
      version: 7,
    })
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
    await mountPage(ctx)
    buttons(t('ui.basedata.user.action.enable'))[0]?.click()
    await settle()

    expect(document.body.textContent).toContain(
      t('error.basedata.user.limit_reached', { used: 5, limit: 5 }),
    )
  })
})
