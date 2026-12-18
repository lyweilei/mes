import type { TenantDto } from '@mes/api-client'
import { createAppI18n, type OpsApiClients } from '@mes/shared'
import { flushPromises, mount } from '@vue/test-utils'
import ElementPlus from 'element-plus'
import { afterEach, describe, expect, it, vi } from 'vitest'

import { API_CLIENTS } from '@/platform/context'

import TenantUserLimitDialog from './TenantUserLimitDialog.vue'

const i18n = createAppI18n()

const tenant = { id: 't1', userLimit: 10, modules: ['basedata'] } as unknown as TenantDto

function mountDialog(updateTenantUserLimit: ReturnType<typeof vi.fn>) {
  return mount(TenantUserLimitDialog, {
    props: { modelValue: false, tenant },
    global: {
      plugins: [ElementPlus, i18n],
      provide: {
        [API_CLIENTS]: { tenants: { updateTenantUserLimit } } as unknown as OpsApiClients,
      },
    },
    attachTo: document.body,
  })
}

describe('TenantUserLimitDialog', () => {
  afterEach(() => {
    document.body.innerHTML = ''
  })

  it('以当前用户数为起点，确认后提交并回传租户', async () => {
    const saved = { ...tenant, userLimit: 10 } as TenantDto
    const update = vi.fn().mockResolvedValue(saved)
    const wrapper = mountDialog(update)
    await wrapper.setProps({ modelValue: true })
    await flushPromises()

    document.body.querySelector<HTMLButtonElement>('.tenant-user-limit__submit')!.click()
    await flushPromises()

    expect(update).toHaveBeenCalledWith('t1', { userLimit: 10 })
    expect(wrapper.emitted('saved')?.[0]).toEqual([saved])
    expect(wrapper.emitted('update:modelValue')?.at(-1)).toEqual([false])
  })

  it('接口返回 userLimit 字段错误时显示在表单项上，不关闭', async () => {
    const update = vi.fn().mockRejectedValue(
      Object.assign(new Error('x'), {
        type: 'about:blank',
        status: 400,
        code: 'common.validation.failed',
        messageKey: 'error.common.validation.failed',
        traceId: '00-4bf92f3577b34da6a3ce929d0e0e4736-00f067aa0ba902b7-01',
        errors: [{ field: 'userLimit', messageKey: 'validation.max', args: { max: 100000 } }],
      }),
    )
    const wrapper = mountDialog(update)
    await wrapper.setProps({ modelValue: true })
    await flushPromises()

    document.body.querySelector<HTMLButtonElement>('.tenant-user-limit__submit')!.click()
    await flushPromises()

    expect(wrapper.emitted('saved')).toBeUndefined()
    expect(document.body.querySelector('.el-form-item.is-error')).not.toBeNull()
  })
})
