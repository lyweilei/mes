import type { ProblemDetails, UserDto } from '@mes/api-client'
import { createAppI18n } from '@mes/shared'
import { flushPromises, mount } from '@vue/test-utils'
import ElementPlus from 'element-plus'
import { describe, expect, it, vi } from 'vitest'

import { API_CLIENTS, type ApiClients } from '@/platform/api/api-clients'

import UserPhoneChangeDialog from './UserPhoneChangeDialog.vue'

const i18n = createAppI18n()
const t = i18n.global.t

const user: UserDto = {
  id: 'u1',
  account: 'zhang',
  name: '张三',
  phone: '13900139000',
  departmentIds: [],
  isEnabled: true,
  isTenantAdmin: false,
  version: 3,
  createdAt: '',
  updatedAt: '',
}

function setup() {
  return {
    basedata: {
      sendUserPhoneChangeCode: vi.fn(() =>
        Promise.resolve({ resendAfterSeconds: 60, expiresInSeconds: 300 }),
      ),
      changeUserPhone: vi.fn(() => Promise.resolve({ ...user, phone: '13700137000' })),
      getUser: vi.fn(() => Promise.resolve({ ...user, version: 9 })),
    },
  }
}

async function mountDialog(api: ReturnType<typeof setup>) {
  document.body.innerHTML = ''
  const wrapper = mount(UserPhoneChangeDialog, {
    props: { open: false, user },
    global: {
      plugins: [ElementPlus, i18n],
      provide: { [API_CLIENTS]: api as unknown as ApiClients },
    },
    attachTo: document.body,
  })
  await wrapper.setProps({ open: true })
  await flushPromises()
  return wrapper
}

const button = (text: string) =>
  [...document.body.querySelectorAll('button')].find((b) => b.textContent?.trim() === text)
const inputs = () => [...document.body.querySelectorAll<HTMLInputElement>('.el-form input')]
function type(input: HTMLInputElement | undefined, value: string): void {
  input!.value = value
  input!.dispatchEvent(new Event('input'))
}

const problem = (code: string): ProblemDetails => ({
  status: 422,
  code,
  messageKey: `error.${code}`,
  traceId: 'x',
})

const sendLabel = () => t('ui.basedata.user.phone.send_code')
const confirmLabel = () => t('ui.basedata.user.phone.confirm')

describe('UserPhoneChangeDialog', () => {
  it('没有获取验证码前，验证码输入框与确认按钮不可用', async () => {
    await mountDialog(setup())

    const [, code] = inputs()
    expect(code?.disabled).toBe(true)
    expect(button(confirmLabel())?.disabled).toBe(true)
  })

  it('新手机号本地校验：格式不对、与当前相同都不发请求', async () => {
    const api = setup()
    await mountDialog(api)
    const [phone] = inputs()

    type(phone, '123')
    button(sendLabel())?.click()
    await vi.waitFor(() => expect(document.body.textContent).toContain(t('validation.pattern')))

    type(phone, '13900139000')
    button(sendLabel())?.click()
    await vi.waitFor(() =>
      expect(document.body.textContent).toContain(t('ui.basedata.user.phone.same_as_current')),
    )
    expect(api.basedata.sendUserPhoneChangeCode).not.toHaveBeenCalled()
  })

  it('获取验证码后进入倒计时并开放验证码输入，确认时带新号码、验证码与版本', async () => {
    const api = setup()
    const wrapper = await mountDialog(api)
    const [phone, code] = inputs()
    type(phone, ' 13700137000 ')
    button(sendLabel())?.click()
    await flushPromises()

    expect(api.basedata.sendUserPhoneChangeCode).toHaveBeenCalledWith('u1', {
      newPhone: '13700137000',
    })
    expect(code?.disabled).toBe(false)
    expect(document.body.textContent).toContain(
      t('ui.basedata.user.phone.resend_after', { seconds: 60 }),
    )

    type(code, '123456')
    button(confirmLabel())?.click()
    await flushPromises()

    expect(api.basedata.changeUserPhone).toHaveBeenCalledWith('u1', {
      newPhone: '13700137000',
      code: '123456',
      version: 3,
    })
    expect(wrapper.emitted('changed')).toHaveLength(1)
  })

  it('验证码为空：不发请求', async () => {
    const api = setup()
    await mountDialog(api)
    type(inputs()[0], '13700137000')
    button(sendLabel())?.click()
    await flushPromises()

    button(confirmLabel())?.click()
    await flushPromises()

    expect(api.basedata.changeUserPhone).not.toHaveBeenCalled()
    await vi.waitFor(() => expect(document.body.textContent).toContain(t('validation.required')))
  })

  it('新号码已被占用：提示在新手机号下，不进入倒计时', async () => {
    const api = setup()
    api.basedata.sendUserPhoneChangeCode.mockRejectedValueOnce(problem('auth.phone.occupied'))
    const wrapper = await mountDialog(api)
    type(inputs()[0], '13700137000')
    button(sendLabel())?.click()

    await vi.waitFor(() =>
      expect(document.body.textContent).toContain(t('error.auth.phone.occupied')),
    )
    expect(inputs()[1]?.disabled).toBe(true)
    expect(wrapper.props('open')).toBe(true)
  })

  it('验证码错误：提示在验证码下，对话框保持打开', async () => {
    const api = setup()
    api.basedata.changeUserPhone.mockRejectedValueOnce(problem('auth.sms.code_invalid'))
    const wrapper = await mountDialog(api)
    type(inputs()[0], '13700137000')
    button(sendLabel())?.click()
    await flushPromises()
    type(inputs()[1], '000000')
    button(confirmLabel())?.click()

    await vi.waitFor(() =>
      expect(document.body.textContent).toContain(t('error.auth.sms.code_invalid')),
    )
    expect(wrapper.emitted('changed')).toBeUndefined()
    expect(wrapper.props('open')).toBe(true)
  })

  it('版本冲突：确认后重新加载，用新版本号', async () => {
    const api = setup()
    api.basedata.changeUserPhone.mockRejectedValueOnce(problem('common.concurrency.conflict'))
    await mountDialog(api)
    type(inputs()[0], '13700137000')
    button(sendLabel())?.click()
    await flushPromises()
    type(inputs()[1], '123456')
    button(confirmLabel())?.click()
    await flushPromises()

    ;(
      document.body.querySelector('.el-message-box__btns .el-button--primary') as HTMLElement
    ).click()
    await flushPromises()

    expect(api.basedata.getUser).toHaveBeenCalledWith('u1')
    button(confirmLabel())?.click()
    await flushPromises()
    expect(api.basedata.changeUserPhone).toHaveBeenLastCalledWith(
      'u1',
      expect.objectContaining({ version: 9 }),
    )
  })
})
