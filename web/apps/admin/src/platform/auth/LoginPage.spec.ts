import type { ProblemDetails, SmsCodeSent } from '@mes/api-client'
import { createAppI18n } from '@mes/shared'
import { flushPromises, mount } from '@vue/test-utils'
import ElementPlus from 'element-plus'
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import { createMemoryHistory, createRouter } from 'vue-router'

import { API_CLIENTS, type ApiClients } from '@/platform/api/api-clients'

import { AUTH_SESSION } from './auth-context'
import LoginPage from './LoginPage.vue'

const i18n = createAppI18n()
const t = i18n.global.t

const problem = (
  code: string,
  extra: Partial<ProblemDetails> = {},
  status = 400,
): ProblemDetails => ({ status, code, messageKey: `error.${code}`, traceId: 'trace-1', ...extra })

function fakeAuth() {
  return {
    session: {
      isAuthenticated: vi.fn(() => false),
      signIn: vi.fn(() => Promise.resolve()),
      signOut: vi.fn(() => Promise.resolve()),
    },
    authClient: {
      sendSmsCode: vi.fn((): Promise<SmsCodeSent> =>
        Promise.resolve({ resendAfterSeconds: 60, expiresInSeconds: 300 }),
      ),
    },
  }
}

async function mountPage(auth = fakeAuth(), path = '/login') {
  const router = createRouter({
    history: createMemoryHistory(),
    routes: [
      { path: '/login', name: 'login', component: LoginPage },
      { path: '/:any(.*)*', component: { render: () => null } },
    ],
  })
  await router.push(path)
  const wrapper = mount(LoginPage, {
    global: {
      plugins: [ElementPlus, i18n, router],
      provide: {
        [AUTH_SESSION]: auth.session,
        [API_CLIENTS]: { auth: auth.authClient } as unknown as ApiClients,
      },
    },
    attachTo: document.body,
  })
  const phone = wrapper.find('.login-page__phone input')
  const code = wrapper.find('.login-page__code-input input')
  const send = wrapper.find('.login-page__send')
  const submit = async () => {
    await wrapper.get('#login-agree').setValue(true)
    await wrapper.find('form').trigger('submit')
  }
  return { wrapper, router, auth, phone, code, send, submit }
}

/** 等待异步处理完成；Element Plus 的字段错误显示有约 100ms 防抖 */
async function settle() {
  await flushPromises()
  vi.advanceTimersByTime(200)
  await flushPromises()
}

const noticeText = (wrapper: { find(s: string): { text(): string } }) =>
  wrapper.find('.login-page__notice').text()

describe('LoginPage', () => {
  beforeEach(() => {
    vi.useFakeTimers({ shouldAdvanceTime: true })
  })
  afterEach(() => {
    vi.useRealTimers()
    document.body.innerHTML = ''
  })

  it('扫码登录直接加载微信面板，不显示协议或改变手机号登录的勾选状态', async () => {
    const { wrapper } = await mountPage()
    await wrapper.get('#tab-wechat').trigger('click')
    await settle()
    const panel = wrapper.get('#pane-wechat')
    expect(panel.find('.wechat-panel').exists()).toBe(true)
    expect(panel.find('input[type="checkbox"]').exists()).toBe(false)
    await wrapper.get('#tab-sms').trigger('click')
    expect(wrapper.get<HTMLInputElement>('#login-agree').element.checked).toBe(false)
    wrapper.unmount()
  })

  it('切换密码登录保留手机号和协议状态，支持密码显隐和切回验证码', async () => {
    const { wrapper, phone } = await mountPage()
    await phone.setValue('13800138000')
    await wrapper.get('#login-agree').setValue(true)
    await wrapper.get('.switch').trigger('click')
    const password = () => wrapper.get('.password-login__password input')
    expect((wrapper.get('.password-login__phone input').element as HTMLInputElement).value).toBe(
      '13800138000',
    )
    expect((wrapper.get('#login-agree').element as HTMLInputElement).checked).toBe(true)
    expect(wrapper.find('.password-login__factory-code').exists()).toBe(false)
    expect(password().attributes('type')).toBe('password')
    await wrapper.get('.password-login__password button').trigger('click')
    expect(password().attributes('type')).toBe('text')
    await wrapper.get('.switch').trigger('click')
    expect(wrapper.find('.login-page__code-input').exists()).toBe(true)
  })

  it('手机号、验证码或密码未通过校验时不弹协议框', async () => {
    const { wrapper, phone, code } = await mountPage()
    const submitInvalid = async () => {
      await wrapper.get('form').trigger('submit')
      await settle()
      expect(document.querySelector('.consent-dialog')).toBeNull()
    }
    await submitInvalid()
    await phone.setValue('13800138000')
    await code.setValue('123')
    await submitInvalid()
    await phone.setValue('')
    await wrapper.get('.switch').trigger('click')
    await submitInvalid()
    expect(wrapper.findAll('form .el-form-item__error').map((item) => item.text())).toEqual([
      t('ui.auth.login.phone_invalid'),
      t('ui.auth.login.password_invalid'),
    ])
    await wrapper.get('form input').setValue('13800138000')
    await settle()
    expect(wrapper.findAll('form .el-form-item__error').map((item) => item.text())).toEqual([
      t('ui.auth.login.password_invalid'),
    ])
    wrapper.unmount()
  })

  it('未勾选时阻止登录，拒绝后可重新确认并且只提交一次', async () => {
    const { wrapper, phone, code, auth } = await mountPage()
    await phone.setValue('13800138000')
    await code.setValue('123456')
    const clickAction = async (index: number) => {
      const actions = document.querySelectorAll<HTMLButtonElement>(
        '.consent-dialog .el-dialog__footer button',
      )
      actions[index]!.click()
      await settle()
    }
    await wrapper.get('form').trigger('submit')
    await settle()
    expect(auth.session.signIn).not.toHaveBeenCalled()
    await clickAction(0)
    expect(auth.session.signIn).not.toHaveBeenCalled()
    expect((wrapper.get('#login-agree').element as HTMLInputElement).checked).toBe(false)
    await wrapper.get('form').trigger('submit')
    await settle()
    await clickAction(1)
    expect((wrapper.get('#login-agree').element as HTMLInputElement).checked).toBe(true)
    expect(auth.session.signIn).toHaveBeenCalledTimes(1)
    wrapper.unmount()
  })

  it('手机号格式不对时不发验证码', async () => {
    const { wrapper, auth, phone, send } = await mountPage()
    await phone.setValue('12345')
    await send.trigger('click')
    await settle()

    expect(auth.authClient.sendSmsCode).not.toHaveBeenCalled()
    expect(wrapper.text()).toContain(t('ui.auth.login.phone_invalid'))
  })

  it('发送成功后提示并开始倒计时', async () => {
    const { wrapper, auth, phone, send } = await mountPage()
    await phone.setValue(' 13800138000 ')
    await send.trigger('click')
    await settle()

    expect(auth.authClient.sendSmsCode).toHaveBeenCalledWith({ phone: '13800138000' })
    expect(noticeText(wrapper)).toBe(t('ui.auth.login.code_sent', { minutes: 5 }))
    expect(send.text()).toBe(t('ui.auth.login.resend_after', { seconds: 60 }))
    expect(send.attributes('disabled')).toBeDefined()

    vi.advanceTimersByTime(60_000)
    await flushPromises()
    expect(send.text()).toBe(t('ui.auth.login.send_sms'))
    expect(send.attributes('disabled')).toBeUndefined()
  })

  it('发送过于频繁时按返回的秒数倒计时并提示', async () => {
    const auth = fakeAuth()
    const limited = problem('auth.sms.rate_limited', { args: { seconds: 42 } }, 429)
    auth.authClient.sendSmsCode.mockRejectedValueOnce(limited)
    const { wrapper, phone, send } = await mountPage(auth)
    await phone.setValue('13800138000')
    await send.trigger('click')
    await settle()

    expect(noticeText(wrapper)).toBe(t('error.auth.sms.rate_limited', { seconds: 42 }))
    expect(send.text()).toBe(t('ui.auth.login.resend_after', { seconds: 42 }))
  })

  it('多工厂手机号按需填写工厂代码，换号后清空', async () => {
    const auth = fakeAuth()
    auth.authClient.sendSmsCode.mockRejectedValueOnce(problem('auth.login.factory_required'))
    const { wrapper, phone, send } = await mountPage(auth)
    const factory = () => wrapper.find('.login-page__factory-code input')
    expect(factory().exists()).toBe(false)
    await phone.setValue('13800138000')
    await send.trigger('click')
    await settle()
    await factory().setValue(' A01 ')
    await send.trigger('click')
    await settle()
    expect(auth.authClient.sendSmsCode).toHaveBeenLastCalledWith({
      phone: '13800138000',
      factoryCode: 'A01',
    })
    await phone.setValue('13800138001')
    expect(factory().exists()).toBe(false)
  })

  it('账号不可用时显示统一文案', async () => {
    const auth = fakeAuth()
    auth.authClient.sendSmsCode.mockRejectedValueOnce(problem('auth.login.unavailable'))
    const { wrapper, phone, send } = await mountPage(auth)
    await phone.setValue('13800138000')
    await send.trigger('click')
    await settle()

    expect(noticeText(wrapper)).toBe(t('error.auth.login.unavailable'))
  })

  it('登录成功后回到回跳地址', async () => {
    const { auth, router, phone, code, submit } = await mountPage(
      fakeAuth(),
      '/login?redirect=/basedata/material',
    )
    await phone.setValue('13800138000')
    await code.setValue('123456')
    await submit()
    await settle()

    expect(auth.session.signIn).toHaveBeenCalledWith('13800138000', '123456')
    expect(router.currentRoute.value.fullPath).toBe('/basedata/material')
  })

  it('验证码格式不对时不提交', async () => {
    const { wrapper, auth, phone, code, submit } = await mountPage()
    await phone.setValue('13800138000')
    await code.setValue('12ab')
    await submit()
    await settle()

    expect(auth.session.signIn).not.toHaveBeenCalled()
    expect(wrapper.text()).toContain(t('ui.auth.login.code_invalid'))
  })

  it.each(['auth.sms.code_expired', 'auth.sms.attempts_exceeded'])(
    '%s：提示并清空验证码',
    async (errorCode) => {
      const auth = fakeAuth()
      auth.session.signIn.mockRejectedValueOnce(problem(errorCode))
      const { wrapper, router, phone, code, submit } = await mountPage(auth)
      await phone.setValue('13800138000')
      await code.setValue('123456')
      await submit()
      await settle()

      expect(noticeText(wrapper)).toBe(t(`error.${errorCode}`))
      expect((code.element as HTMLInputElement).value).toBe('')
      expect(router.currentRoute.value.name).toBe('login')
    },
  )

  it('验证码错误时保留输入', async () => {
    const auth = fakeAuth()
    auth.session.signIn.mockRejectedValueOnce(problem('auth.sms.code_invalid'))
    const { wrapper, phone, code, submit } = await mountPage(auth)
    await phone.setValue('13800138000')
    await code.setValue('123456')
    await submit()
    await settle()

    expect(noticeText(wrapper)).toBe(t('error.auth.sms.code_invalid'))
    expect((code.element as HTMLInputElement).value).toBe('123456')
  })

  it('字段级错误显示在对应输入框下，修改后消失', async () => {
    const auth = fakeAuth()
    auth.session.signIn.mockRejectedValueOnce(
      problem('common.validation.failed', {
        errors: [{ field: 'code', code: 'validation.required', messageKey: 'validation.required' }],
      }),
    )
    const { wrapper, phone, code, submit } = await mountPage(auth)
    await phone.setValue('13800138000')
    await code.setValue('123456')
    await submit()
    await settle()

    expect(wrapper.find('.login-page__notice').exists()).toBe(false)
    expect(wrapper.find('.el-form-item__error').text()).toBe(t('validation.required'))

    await code.setValue('654321')
    await settle()
    expect(wrapper.find('.el-form-item__error').exists()).toBe(false)
  })

  it.each([
    [new TypeError('Failed to fetch'), 'common.error.network'],
    [new Error('boom'), 'common.error.unexpected'],
  ])('非 ProblemDetails 错误（%s）给出通用提示', async (error, key) => {
    const auth = fakeAuth()
    auth.session.signIn.mockRejectedValueOnce(error)
    const { wrapper, phone, code, submit } = await mountPage(auth)
    await phone.setValue('13800138000')
    await code.setValue('123456')
    await submit()
    await settle()

    expect(noticeText(wrapper)).toBe(t(key))
  })

  it('服务端错误文案带追踪号', async () => {
    const auth = fakeAuth()
    auth.session.signIn.mockRejectedValueOnce(problem('common.server.error', {}, 500))
    const { wrapper, phone, code, submit } = await mountPage(auth)
    await phone.setValue('13800138000')
    await code.setValue('123456')
    await submit()
    await settle()

    expect(noticeText(wrapper)).toContain('trace-1')
  })
})
