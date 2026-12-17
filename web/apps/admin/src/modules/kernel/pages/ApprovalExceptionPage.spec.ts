import type { ApprovalInstanceSummaryDto } from '@mes/api-client'
import { createAppI18n } from '@mes/shared'
import { flushPromises, mount } from '@vue/test-utils'
import ElementPlus from 'element-plus'
import { createPinia, setActivePinia } from 'pinia'
import { beforeEach, describe, expect, it, vi } from 'vitest'

import { API_CLIENTS, type ApiClients } from '@/platform/api/api-clients'

import ApprovalExceptionPage from './ApprovalExceptionPage.vue'

const i18n = createAppI18n()

const suspended: ApprovalInstanceSummaryDto = {
  id: 'inst-1',
  objectCode: 'basedata.bom',
  recordId: 'rec-1',
  recordLabel: 'BOM-001',
  status: 'suspended',
  initiatorId: 'u-2',
  currentNode: 0,
  hasProcessedTask: false,
  suspendReason: { key: 'department_no_leader', args: { department: '装配车间' } },
  submittedAt: '2026-12-16T01:00:00Z',
}

function setup(
  items: ApprovalInstanceSummaryDto[] = [suspended],
  nextCursor: string | null = null,
) {
  const pinia = createPinia()
  setActivePinia(pinia)
  const api = {
    kernel: {
      listApprovalSuspended: vi.fn(() => Promise.resolve({ items, nextCursor })),
      returnApprovalToInitiator: vi.fn(() => Promise.resolve()),
      getApprovalInstance: vi.fn(),
    },
    basedata: {
      getUserNames: vi.fn((ids: string[]) =>
        Promise.resolve({ items: ids.map((id) => ({ id, name: `用户${id}` })) }),
      ),
    },
  }
  return { pinia, api }
}

async function mountPage(ctx: ReturnType<typeof setup>) {
  document.body.innerHTML = ''
  const wrapper = mount(ApprovalExceptionPage, {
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

describe('ApprovalExceptionPage', () => {
  beforeEach(() => document.body.replaceChildren())

  it('列出挂起流程：单据、发起人姓名与挂起原因', async () => {
    const wrapper = await mountPage(setup())
    expect(wrapper.text()).toContain('BOM-001')
    expect(wrapper.text()).toContain('用户u-2')
    expect(wrapper.find('[data-field="reason"]').text()).toBe('「装配车间」未设置负责人')
  })

  it('没有原因或原因键未知时显示未记录原因，不露出资源键', async () => {
    const wrapper = await mountPage(
      setup([
        { ...suspended, id: 'a', suspendReason: undefined },
        { ...suspended, id: 'b', suspendReason: { key: 'brand_new', args: {} } },
      ]),
    )
    const texts = wrapper.findAll('[data-field="reason"]').map((w) => w.text())
    expect(texts).toEqual(['未记录原因', '未记录原因'])
  })

  it('没有数据时显示空状态', async () => {
    const wrapper = await mountPage(setup([]))
    expect(wrapper.text()).toContain('暂无异常挂起的流程')
  })

  it('打回发起人：确认后调用接口并刷新列表', async () => {
    const ctx = setup()
    const wrapper = await mountPage(ctx)
    await wrapper.find('[data-action="return"]').trigger('click')
    await flushPromises()
    byText('.el-message-box button', '确定')!.click()
    await flushPromises()
    expect(ctx.api.kernel.returnApprovalToInitiator).toHaveBeenCalledWith('inst-1')
    expect(ctx.api.kernel.listApprovalSuspended).toHaveBeenCalledTimes(2)
  })

  it('取消确认框不调用接口', async () => {
    const ctx = setup()
    const wrapper = await mountPage(ctx)
    await wrapper.find('[data-action="return"]').trigger('click')
    await flushPromises()
    byText('.el-message-box button', '取消')!.click()
    await flushPromises()
    expect(ctx.api.kernel.returnApprovalToInitiator).not.toHaveBeenCalled()
  })

  it('打回失败（如已被处理）时仍刷新列表', async () => {
    const ctx = setup()
    ctx.api.kernel.returnApprovalToInitiator.mockRejectedValueOnce(new Error('boom'))
    const wrapper = await mountPage(ctx)
    await wrapper.find('[data-action="return"]').trigger('click')
    await flushPromises()
    byText('.el-message-box button', '确定')!.click()
    await flushPromises()
    expect(ctx.api.kernel.listApprovalSuspended).toHaveBeenCalledTimes(2)
  })

  it('有下一页时可加载更多', async () => {
    const ctx = setup([suspended], 'c1')
    const wrapper = await mountPage(ctx)
    await wrapper.find('[data-action="more"]').trigger('click')
    await flushPromises()
    expect(ctx.api.kernel.listApprovalSuspended).toHaveBeenLastCalledWith(undefined, 'c1')
  })
})
