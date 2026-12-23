import { createAppI18n, type OpsApiClients } from '@mes/shared'
import { flushPromises, mount } from '@vue/test-utils'
import ElementPlus from 'element-plus'
import { describe, expect, it, vi } from 'vitest'

import { API_CLIENTS } from '@/platform/context'

import PasswordPage from './PasswordPage.vue'

const i18n = createAppI18n()

function mountPage() {
  const setOperatorPassword = vi.fn(() => Promise.resolve())
  const wrapper = mount(PasswordPage, {
    global: {
      plugins: [ElementPlus, i18n],
      provide: { [API_CLIENTS]: { auth: { setOperatorPassword } } as unknown as OpsApiClients },
    },
  })
  return { wrapper, setOperatorPassword }
}

describe('PasswordPage', () => {
  it('两次新密码不一致不提交', async () => {
    const { wrapper, setOperatorPassword } = mountPage()
    await wrapper.find('.password-page__new input').setValue('Passw0rd-1')
    await wrapper.find('.password-page__confirm input').setValue('Passw0rd-2')
    await wrapper.find('form').trigger('submit')
    await flushPromises()

    expect(setOperatorPassword).not.toHaveBeenCalled()
    expect(wrapper.text()).toContain(i18n.global.t('ui.auth.password.mismatch'))
  })

  it('提交当前密码与新密码，成功后清空表单', async () => {
    const { wrapper, setOperatorPassword } = mountPage()
    await wrapper.find('.password-page__current input').setValue('Old-pass-1')
    await wrapper.find('.password-page__new input').setValue('Passw0rd-1')
    await wrapper.find('.password-page__confirm input').setValue('Passw0rd-1')
    await wrapper.find('form').trigger('submit')
    await flushPromises()

    expect(setOperatorPassword).toHaveBeenCalledWith({
      currentPassword: 'Old-pass-1',
      newPassword: 'Passw0rd-1',
    })
    expect((wrapper.find('.password-page__new input').element as HTMLInputElement).value).toBe('')
  })
})
