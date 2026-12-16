import type { ApprovalInstanceSummaryDto, ApprovalTaskDto } from '@mes/api-client'
import { createAppI18n } from '@mes/shared'
import { flushPromises, mount } from '@vue/test-utils'
import ElementPlus from 'element-plus'
import { createPinia, setActivePinia } from 'pinia'
import { beforeEach, describe, expect, it, vi } from 'vitest'

import { API_CLIENTS, type ApiClients } from '@/platform/api/api-clients'
import { useShellStore } from '@/platform/layout/shell.store'

import ApprovalCenterPage from './ApprovalCenterPage.vue'

const i18n = createAppI18n()

const task: ApprovalTaskDto = {
  id: 'task-1',
  instanceId: 'inst-1',
  objectCode: 'basedata.bom',
  recordId: 'rec-1',
  recordLabel: 'BOM-001',
  initiatorId: 'u-2',
  nodeIndex: 0,
  status: 'pending',
  createdAt: '2026-12-16T01:00:00Z',
}
const started: ApprovalInstanceSummaryDto = {
  id: 'inst-2',
  objectCode: 'basedata.routing',
  recordId: 'rec-2',
  recordLabel: 'RT-001',
  status: 'pending',
  initiatorId: 'u-1',
  currentNode: 0,
  hasProcessedTask: false,
  submittedAt: '2026-12-16T01:00:00Z',
}

function setup(startedItems: ApprovalInstanceSummaryDto[] = [started]) {
  const pinia = createPinia()
  setActivePinia(pinia)
  useShellStore().user = { userId: 'u-1', tenantId: 't', phone: '1' }
  const api = {
    kernel: {
      listApprovalTodo: vi.fn(() => Promise.resolve({ items: [task], nextCursor: null })),
      listApprovalDone: vi.fn(() => Promise.resolve({ items: [], nextCursor: null })),
      listApprovalStarted: vi.fn(() => Promise.resolve({ items: startedItems, nextCursor: 'c1' })),
      approveApprovalTask: vi.fn(() => Promise.resolve()),
      rejectApprovalTask: vi.fn(() => Promise.resolve()),
      transferApprovalTask: vi.fn(() => Promise.resolve()),
      withdrawApproval: vi.fn(() => Promise.resolve()),
      getApprovalInstance: vi.fn(),
    },
    basedata: {
      getUser: vi.fn((id: string) => Promise.resolve({ id, name: `用户${id}` })),
      listUsers: vi.fn(() => Promise.resolve({ items: [], total: 0 })),
    },
  }
  return { pinia, api }
}

async function mountPage(ctx: ReturnType<typeof setup>) {
  document.body.innerHTML = ''
  const wrapper = mount(ApprovalCenterPage, {
    global: {
      plugins: [ElementPlus, i18n, ctx.pinia],
      provide: { [API_CLIENTS]: ctx.api as unknown as ApiClients },
    },
    attachTo: document.body,
  })
  await flushPromises()
  return wrapper
}

const byText = (selector: string, text: string) =>
  [...document.body.querySelectorAll<HTMLElement>(selector)].find((el) =>
    el.textContent?.includes(text),
  )

describe('ApprovalCenterPage', () => {
  beforeEach(() => document.body.replaceChildren())

  it('默认显示我的待办，含单据与发起人姓名', async () => {
    const ctx = setup()
    const wrapper = await mountPage(ctx)
    expect(ctx.api.kernel.listApprovalTodo).toHaveBeenCalledOnce()
    expect(wrapper.text()).toContain('BOM-001')
    expect(wrapper.text()).toContain('用户u-2')
  })

  it('同意：带附言调用接口并刷新列表', async () => {
    const ctx = setup()
    const wrapper = await mountPage(ctx)
    await wrapper.find('[data-action="approve"]').trigger('click')
    await flushPromises()
    const textarea = document.body.querySelector<HTMLTextAreaElement>('textarea')!
    textarea.value = '同意'
    textarea.dispatchEvent(new Event('input'))
    byText('button', '确定')!.click()
    await flushPromises()
    expect(ctx.api.kernel.approveApprovalTask).toHaveBeenCalledWith('task-1', { comment: '同意' })
    expect(ctx.api.kernel.listApprovalTodo).toHaveBeenCalledTimes(2)
  })

  it('驳回必须填写附言，不填不调用接口', async () => {
    const ctx = setup()
    const wrapper = await mountPage(ctx)
    await wrapper.find('[data-action="reject"]').trigger('click')
    await flushPromises()
    byText('button', '确定')!.click()
    await flushPromises()
    expect(ctx.api.kernel.rejectApprovalTask).not.toHaveBeenCalled()
    expect(document.body.querySelector('.el-form-item.is-error')).not.toBeNull()
  })

  it('转交必须选择用户', async () => {
    const ctx = setup()
    const wrapper = await mountPage(ctx)
    await wrapper.find('[data-action="transfer"]').trigger('click')
    await flushPromises()
    byText('button', '确定')!.click()
    await flushPromises()
    expect(ctx.api.kernel.transferApprovalTask).not.toHaveBeenCalled()
    expect(document.body.querySelector('.el-form-item.is-error')).not.toBeNull()
  })

  it('我发起的：待审批可撤回，有下一页时可加载更多', async () => {
    const ctx = setup()
    const wrapper = await mountPage(ctx)
    const tabs = wrapper.findAll('.el-tabs__item')
    await tabs[2]!.trigger('click')
    await flushPromises()
    expect(wrapper.text()).toContain('RT-001')

    await wrapper.find('[data-action="more"]').trigger('click')
    await flushPromises()
    expect(ctx.api.kernel.listApprovalStarted).toHaveBeenLastCalledWith(undefined, 'c1')

    await wrapper.find('[data-action="withdraw"]').trigger('click')
    await flushPromises()
    byText('.el-message-box button', '确定')!.click()
    await flushPromises()
    expect(ctx.api.kernel.withdrawApproval).toHaveBeenCalledWith('inst-2')
  })

  describe('撤回按钮的显示条件', () => {
    async function withdrawVisible(item: ApprovalInstanceSummaryDto): Promise<boolean> {
      const wrapper = await mountPage(setup([item]))
      await wrapper.findAll('.el-tabs__item')[2]!.trigger('click')
      await flushPromises()
      return wrapper.find('[data-action="withdraw"]').exists()
    }

    it('挂起且首节点无人处理：显示', async () => {
      expect(await withdrawVisible({ ...started, status: 'suspended' })).toBe(true)
    })

    it('已有人处理过：不显示', async () => {
      expect(await withdrawVisible({ ...started, hasProcessedTask: true })).toBe(false)
      expect(
        await withdrawVisible({ ...started, status: 'suspended', hasProcessedTask: true }),
      ).toBe(false)
    })

    it('不在首节点：不显示', async () => {
      expect(await withdrawVisible({ ...started, currentNode: 1 })).toBe(false)
      expect(await withdrawVisible({ ...started, status: 'suspended', currentNode: 1 })).toBe(false)
    })

    it('已结束的实例：不显示', async () => {
      expect(await withdrawVisible({ ...started, status: 'approved' })).toBe(false)
    })
  })
})
