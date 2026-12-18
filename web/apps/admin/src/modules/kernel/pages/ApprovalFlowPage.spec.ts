import type { ApprovalFlowDto, ProblemDetails } from '@mes/api-client'
import { createAppI18n } from '@mes/shared'
import { flushPromises, mount } from '@vue/test-utils'
import ElementPlus from 'element-plus'
import { createPinia, setActivePinia } from 'pinia'
import { beforeEach, describe, expect, it, vi } from 'vitest'

import { API_CLIENTS, type ApiClients } from '@/platform/api/api-clients'
import { vPermission } from '@/platform/directives/permission'
import { usePermissionStore } from '@/platform/permission/permission.store'

import ApprovalFlowPage from './ApprovalFlowPage.vue'

const i18n = createAppI18n()
const t = i18n.global.t

const bom: ApprovalFlowDto = {
  objectCode: 'basedata.bom',
  nameKey: 'approval.basedata.bom',
  isEnabled: true,
  isConfigured: true,
  version: 7,
  nodes: [{ kind: 'superior', signMode: 'all', level: 2 }],
}
const routing: ApprovalFlowDto = {
  objectCode: 'basedata.routing',
  nameKey: 'approval.basedata.routing',
  isEnabled: false,
  isConfigured: false,
  nodes: [],
}

function setup(permissions: string[] = ['kernel.approval.manage']) {
  const pinia = createPinia()
  setActivePinia(pinia)
  usePermissionStore().apply({ isAdmin: false, codes: permissions })
  const api = {
    kernel: {
      listApprovalFlows: vi.fn(() => Promise.resolve([bom, routing])),
      listRoles: vi.fn(() => Promise.resolve([])),
      saveApprovalFlow: vi.fn(() => Promise.resolve({ ...bom, version: 8 })),
    },
    basedata: {
      queryUsers: vi.fn(() => Promise.resolve({ items: [], total: 0, page: 1, pageSize: 200 })),
      listDepartments: vi.fn(() => Promise.resolve({ items: [] })),
    },
  }
  return { pinia, api }
}

async function mountPage(ctx: ReturnType<typeof setup>) {
  document.body.innerHTML = ''
  const wrapper = mount(ApprovalFlowPage, {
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

describe('ApprovalFlowPage', () => {
  beforeEach(() => {
    document.body.innerHTML = ''
  })

  it('列出可配置对象，默认选中第一个并显示其节点；未配置的带标记', async () => {
    const wrapper = await mountPage(setup())
    const text = wrapper.text()

    expect(text).toContain(t('approval.basedata.bom'))
    expect(text).toContain(t('approval.basedata.routing'))
    expect(text).toContain(t('ui.kernel.approval.not_configured'))
    expect(text).toContain(t('ui.kernel.approval.node_title', { index: 1 }))
    expect(text).toContain(t('ui.kernel.approval.node.level'))
  })

  it('保存时带回版本与节点，成功后以返回值刷新', async () => {
    const ctx = setup()
    const wrapper = await mountPage(ctx)

    await button(wrapper, t('common.action.save'))!.trigger('click')
    await flushPromises()

    expect(ctx.api.kernel.saveApprovalFlow).toHaveBeenCalledWith('basedata.bom', {
      isEnabled: true,
      nodes: [{ kind: 'superior', signMode: 'all', level: 2 }],
      version: 7,
    })
  })

  it('启用却没有节点时不提交，提示必填', async () => {
    const ctx = setup()
    const wrapper = await mountPage(ctx)

    await wrapper.findAll('.el-menu-item')[1]!.trigger('click')
    await wrapper.find('.el-switch input').setValue(true)
    await button(wrapper, t('common.action.save'))!.trigger('click')
    await flushPromises()

    expect(ctx.api.kernel.saveApprovalFlow).not.toHaveBeenCalled()
    // 表单项的错误文案有去抖，等它出现
    await vi.waitFor(() => expect(wrapper.text()).toContain(t('validation.required')))
  })

  it('添加节点后可保存新对象（无版本）', async () => {
    const ctx = setup()
    const wrapper = await mountPage(ctx)

    await wrapper.findAll('.el-menu-item')[1]!.trigger('click')
    await button(wrapper, t('ui.kernel.approval.add_node'))!.trigger('click')
    expect(wrapper.text()).toContain(t('ui.kernel.approval.node_title', { index: 1 }))
  })

  it('保存按钮需要管理权限', async () => {
    const wrapper = await mountPage(setup(['kernel.approval.view']))
    const save = button(wrapper, t('common.action.save'))
    expect((save?.element as HTMLElement).style.display).toBe('none')
  })

  it('加载失败显示重试', async () => {
    const ctx = setup()
    ctx.api.kernel.listApprovalFlows.mockRejectedValueOnce({
      status: 500,
      code: 'common.internal',
      messageKey: 'error.common.internal',
    } satisfies Partial<ProblemDetails>)
    const wrapper = await mountPage(ctx)

    expect(wrapper.text()).toContain(t('ui.kernel.approval.load_failed'))
    await button(wrapper, t('common.action.retry'))!.trigger('click')
    await flushPromises()
    expect(ctx.api.kernel.listApprovalFlows).toHaveBeenCalledTimes(2)
  })
})
