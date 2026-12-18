import type { RoleDto, RoleSummaryDto } from '@mes/api-client'
import { createAppI18n } from '@mes/shared'
import { flushPromises, mount } from '@vue/test-utils'
import ElementPlus, { ElMessageBox } from 'element-plus'
import { createPinia, setActivePinia } from 'pinia'
import { beforeEach, describe, expect, it, vi } from 'vitest'

import { API_CLIENTS, type ApiClients } from '@/platform/api/api-clients'
import { vPermission } from '@/platform/directives/permission'
import { usePermissionStore } from '@/platform/permission/permission.store'

import RoleManagePage from './RoleManagePage.vue'

const i18n = createAppI18n()
const t = i18n.global.t

const adminRole: RoleDto = {
  id: 'r0',
  name: 'admin',
  nameKey: 'enum.kernel.preset_role.admin',
  isPreset: true,
  presetKey: 'admin',
  defaultScope: 'all',
  permissions: [],
  dataScopes: [],
  fieldRules: [],
  userIds: [],
  version: 1,
}
const custom: RoleDto = {
  id: 'r1',
  name: '质检员',
  description: '检验',
  isPreset: false,
  defaultScope: 'self',
  permissions: ['basedata.material.view'],
  dataScopes: [{ objectCode: 'basedata.user', scope: 'department' }],
  fieldRules: [],
  userIds: ['u1'],
  version: 4,
}
const summary = (r: RoleDto): RoleSummaryDto => ({
  id: r.id,
  name: r.name,
  nameKey: r.nameKey ?? null,
  isPreset: r.isPreset,
  userCount: r.userIds.length,
  version: r.version,
})

function setup() {
  const pinia = createPinia()
  setActivePinia(pinia)
  usePermissionStore().apply({ isAdmin: true, codes: [] })
  const roles = [adminRole, custom]
  const api = {
    kernel: {
      listRoles: vi.fn(() => Promise.resolve(roles.map(summary))),
      getPermissionCatalog: vi.fn(() =>
        Promise.resolve({
          items: [
            {
              code: 'basedata.material.view',
              nameKey: 'perm.basedata.material.view',
              module: 'basedata',
            },
            {
              code: 'basedata.material.create',
              nameKey: 'perm.basedata.material.create',
              module: 'basedata',
            },
          ],
          objectCodes: ['basedata.user', 'basedata.material'],
        }),
      ),
      getRole: vi.fn((id: string) => Promise.resolve(roles.find((r) => r.id === id)!)),
      createRole: vi.fn((body: { name?: string | null }) =>
        Promise.resolve({ ...custom, id: 'r2', name: body.name ?? '', version: 1 }),
      ),
      updateRole: vi.fn(() => Promise.resolve({ ...custom, version: 5 })),
      deleteRole: vi.fn(() => Promise.resolve()),
      copyRole: vi.fn(() => Promise.resolve({ ...custom, id: 'r3', name: '副本' })),
      setRoleUsers: vi.fn(() => Promise.resolve({ ...custom, userIds: ['u1'], version: 6 })),
      listFields: vi.fn(() => Promise.resolve([])),
    },
    basedata: {
      queryUsers: vi.fn(() => Promise.resolve({ items: [], total: 0, page: 1, pageSize: 200 })),
    },
  }
  return { pinia, api }
}

async function mountPage(ctx: ReturnType<typeof setup>) {
  document.body.innerHTML = ''
  const wrapper = mount(RoleManagePage, {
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

describe('RoleManagePage', () => {
  beforeEach(() => {
    document.body.innerHTML = ''
  })

  it('预置角色显示预置标记与提示，没有保存 / 删除，只能复制', async () => {
    const wrapper = await mountPage(setup())

    expect(wrapper.text()).toContain(t('enum.kernel.preset_role.admin'))
    expect(wrapper.text()).toContain(t('ui.kernel.role.preset_hint'))
    expect(button(wrapper, t('common.action.save'))).toBeUndefined()
    expect(button(wrapper, t('common.action.delete'))).toBeUndefined()
    expect(button(wrapper, t('ui.kernel.role.copy'))).toBeDefined()
  })

  it('选中自建角色：保存带全部定义与版本号', async () => {
    const ctx = setup()
    const wrapper = await mountPage(ctx)
    await wrapper.findAll('.el-menu-item')[1]?.trigger('click')
    await flushPromises()
    await button(wrapper, t('common.action.save'))?.trigger('click')
    await flushPromises()

    expect(ctx.api.kernel.updateRole).toHaveBeenCalledWith('r1', {
      name: '质检员',
      description: '检验',
      defaultScope: 'self',
      permissions: ['basedata.material.view'],
      dataScopes: [{ objectCode: 'basedata.user', scope: 'department' }],
      fieldRules: [],
      version: 4,
    })
  })

  it('功能权限：勾选对象行即勾选其全部动作', async () => {
    const ctx = setup()
    const wrapper = await mountPage(ctx)
    await wrapper.findAll('.el-menu-item')[1]?.trigger('click')
    await flushPromises()
    await wrapper.findAll('.el-tabs__item')[1]?.trigger('click')
    await flushPromises()
    await wrapper.find('.role-perms__object').trigger('click')
    await flushPromises()
    await button(wrapper, t('common.action.save'))?.trigger('click')
    await flushPromises()

    const body = (
      ctx.api.kernel.updateRole.mock.calls as unknown as [string, unknown][]
    )[0]?.[1] as unknown as {
      permissions: string[]
    }
    expect([...body.permissions].sort()).toEqual([
      'basedata.material.create',
      'basedata.material.view',
    ])
  })

  it('新增角色：名称必填；保存后选中新角色', async () => {
    const ctx = setup()
    const wrapper = await mountPage(ctx)
    await button(wrapper, t('ui.kernel.role.create'))?.trigger('click')
    await button(wrapper, t('common.action.save'))?.trigger('click')
    await flushPromises()
    expect(ctx.api.kernel.createRole).not.toHaveBeenCalled()

    await wrapper.find('.el-form input').setValue('新角色')
    await button(wrapper, t('common.action.save'))?.trigger('click')
    await flushPromises()
    expect(ctx.api.kernel.createRole).toHaveBeenCalledWith(
      expect.objectContaining({ name: '新角色', version: null }),
    )
  })

  it('复制预置角色；删除自建角色需确认', async () => {
    const ctx = setup()
    vi.spyOn(ElMessageBox, 'prompt').mockResolvedValue({
      value: '副本',
      action: 'confirm',
    } as never)
    vi.spyOn(ElMessageBox, 'confirm').mockResolvedValue('confirm' as never)
    const wrapper = await mountPage(ctx)
    await button(wrapper, t('ui.kernel.role.copy'))?.trigger('click')
    await flushPromises()
    expect(ctx.api.kernel.copyRole).toHaveBeenCalledWith('r0', { name: '副本' })

    await wrapper.findAll('.el-menu-item')[1]?.trigger('click')
    await flushPromises()
    await button(wrapper, t('common.action.delete'))?.trigger('click')
    await flushPromises()
    expect(ctx.api.kernel.deleteRole).toHaveBeenCalledWith('r1')
  })
})
