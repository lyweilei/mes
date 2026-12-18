import type { ProblemDetails } from '@mes/api-client'
import { createAppI18n, type OpsApiClients } from '@mes/shared'
import { flushPromises, mount } from '@vue/test-utils'
import ElementPlus from 'element-plus'
import { afterEach, describe, expect, it, vi } from 'vitest'

import { API_CLIENTS } from '@/platform/context'

import AccountCreateDialog from './AccountCreateDialog.vue'

const i18n = createAppI18n()
const t = i18n.global.t

function mountDialog() {
  const accounts = { createOperatorAccount: vi.fn(() => Promise.resolve({})) }
  const wrapper = mount(AccountCreateDialog, {
    props: { modelValue: true },
    global: {
      plugins: [ElementPlus, i18n],
      provide: { [API_CLIENTS]: { accounts } as unknown as OpsApiClients },
    },
    attachTo: document.body,
  })
  const input = (cls: string) => document.body.querySelector<HTMLInputElement>(`${cls} input`)!
  const submit = () => document.body.querySelector<HTMLButtonElement>('.account-create__submit')!
  return { wrapper, accounts, input, submit }
}

async function fill(input: (cls: string) => HTMLInputElement, phone: string, name: string) {
  await flushPromises()
  for (const [cls, value] of [
    ['.account-create__phone', phone],
    ['.account-create__name', name],
  ] as const) {
    const el = input(cls)
    el.value = value
    el.dispatchEvent(new Event('input'))
  }
  await flushPromises()
}

describe('AccountCreateDialog', () => {
  afterEach(() => {
    document.body.innerHTML = ''
  })

  it('填写完整后提交，默认角色为运营人员', async () => {
    const { wrapper, accounts, input, submit } = mountDialog()
    await fill(input, ' 13900139000 ', ' 张三 ')
    submit().click()
    await flushPromises()

    expect(accounts.createOperatorAccount).toHaveBeenCalledWith({
      phone: '13900139000',
      name: '张三',
      role: 'operator',
    })
    expect(wrapper.emitted('created')).toHaveLength(1)
    expect(wrapper.emitted('update:modelValue')?.[0]).toEqual([false])
  })

  it('手机号格式不对或姓名为空时不提交', async () => {
    const { accounts, input, submit } = mountDialog()
    await fill(input, '123', '')
    submit().click()
    await flushPromises()

    expect(accounts.createOperatorAccount).not.toHaveBeenCalled()
  })

  it('手机号已是运营账号时在弹窗里提示', async () => {
    const { wrapper, accounts, input, submit } = mountDialog()
    const duplicated: ProblemDetails = {
      status: 422,
      code: 'ops.account.phone_duplicated',
      messageKey: 'error.ops.account.phone_duplicated',
      traceId: 'trace-1',
    }
    accounts.createOperatorAccount.mockRejectedValueOnce(duplicated as never)
    await fill(input, '13900139000', '张三')
    submit().click()
    await flushPromises()

    expect(document.body.textContent).toContain(t('error.ops.account.phone_duplicated'))
    expect(wrapper.emitted('created')).toBeUndefined()
  })
})
