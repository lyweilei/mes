import type { DepartmentDto, ProblemDetails } from '@mes/api-client'
import { createAppI18n } from '@mes/shared'
import { flushPromises, mount } from '@vue/test-utils'
import ElementPlus, { ElMessageBox } from 'element-plus'
import { createPinia, setActivePinia } from 'pinia'
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'

import { API_CLIENTS, type ApiClients } from '@/platform/api/api-clients'
import { vPermission } from '@/platform/directives/permission'
import { usePermissionStore } from '@/platform/permission/permission.store'

import DepartmentListPage from './DepartmentListPage.vue'

const i18n = createAppI18n()
const t = i18n.global.t

function dep(
  id: string,
  name: string,
  parentId: string | null = null,
  leader?: string,
): DepartmentDto {
  return {
    id,
    code: id.toUpperCase(),
    name,
    parentId,
    leaderUserId: leader ?? null,
    isEnabled: true,
    version: 1,
    createdAt: '',
    updatedAt: '',
  }
}

const items = [dep('a', '生产部', null, 'u1'), dep('b', '装配班', 'a'), dep('c', '质量部')]

function setup(
  permissions: string[] = ['basedata.department.create', 'basedata.department.delete'],
) {
  const pinia = createPinia()
  setActivePinia(pinia)
  usePermissionStore().apply({ isAdmin: false, codes: permissions })
  const api = {
    basedata: {
      listDepartments: vi.fn(() => Promise.resolve({ items })),
      getUser: vi.fn(() => Promise.resolve({ id: 'u1', name: '张三' })),
      deleteDepartment: vi.fn(() => Promise.resolve()),
      listUsers: vi.fn(() => Promise.resolve({ items: [] })),
    },
  }
  return { pinia, api }
}

async function mountPage(ctx: ReturnType<typeof setup>) {
  const wrapper = mount(DepartmentListPage, {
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

describe('DepartmentListPage', () => {
  beforeEach(() => {
    document.body.innerHTML = ''
  })
  afterEach(() => {
    vi.restoreAllMocks()
  })

  it('按上下级显示树，负责人显示姓名', async () => {
    const ctx = setup()
    const wrapper = await mountPage(ctx)
    const text = wrapper.text()

    expect(text).toContain('生产部')
    expect(text).toContain('质量部')
    expect(text).toContain('张三')
    expect(ctx.api.basedata.getUser).toHaveBeenCalledTimes(1)
  })

  it('搜索命中下级时展开其上级', async () => {
    const wrapper = await mountPage(setup())
    await wrapper.find('.department-list__search input').setValue('装配')
    await flushPromises()

    expect(wrapper.text()).toContain('装配班')
    expect(wrapper.text()).not.toContain('质量部')
  })

  it('删除：确认后调用接口并重新加载；后端拒绝时提示', async () => {
    vi.spyOn(ElMessageBox, 'confirm').mockResolvedValue('confirm' as never)
    const ctx = setup()
    const wrapper = await mountPage(ctx)
    const del = wrapper.findAll('button').filter((b) => b.text() === t('common.action.delete'))
    await del[0]?.trigger('click')
    await flushPromises()

    expect(ctx.api.basedata.deleteDepartment).toHaveBeenCalledWith('a')
    expect(ctx.api.basedata.listDepartments).toHaveBeenCalledTimes(2)

    const problem: ProblemDetails = {
      status: 422,
      code: 'basedata.department.has_children',
      messageKey: 'error.basedata.department.has_children',
      traceId: 'x',
    }
    ctx.api.basedata.deleteDepartment.mockRejectedValueOnce(problem)
    await del[0]?.trigger('click')
    await flushPromises()
    expect(document.body.textContent).toContain(t('error.basedata.department.has_children'))
  })

  it('没有权限的操作按钮被隐藏', async () => {
    const wrapper = await mountPage(setup(['basedata.department.create']))
    const del = wrapper.findAll('button').find((b) => b.text() === t('common.action.delete'))

    expect((del?.element as HTMLElement).style.display).toBe('none')
  })

  it('加载失败显示重试', async () => {
    const ctx = setup()
    ctx.api.basedata.listDepartments.mockRejectedValueOnce(new TypeError('network'))
    const wrapper = await mountPage(ctx)
    expect(wrapper.text()).toContain(t('ui.basedata.department.load_failed'))

    await wrapper.find('.el-result button').trigger('click')
    await flushPromises()
    expect(wrapper.text()).toContain('生产部')
  })
})
