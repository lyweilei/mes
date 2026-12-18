import type { ProblemDetails, SmsCodeSent } from '@mes/api-client'
import { createAppI18n, type OpsApiClients } from '@mes/shared'
import { flushPromises, mount } from '@vue/test-utils'
import ElementPlus from 'element-plus'
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import { createMemoryHistory, createRouter } from 'vue-router'

import { API_CLIENTS, AUTH_SESSION } from '@/platform/context'

import LoginPage from './LoginPage.vue'

const i18n = createAppI18n()
const t = i18n.global.t

const problem = (code: string, extra: Partial<ProblemDetails> = {}): ProblemDetails => ({
  status: 400,
  code,
  messageKey: `error.${code}`,
  traceId: 'trace-1',
  ...extra,
})

async function mountPage(path = '/login') {
  const session = {
    isAuthenticated: vi.fn(() => false),
    signIn: vi.fn(() => Promise.resolve()),
    signOut: vi.fn(() => Promise.resolve()),
  }
  const auth = {
    sendOperatorSmsCode: vi.fn((): Promise<SmsCodeSent> =>
      Promise.resolve({ resendAfterSeconds: 60, expiresInSeconds: 300 }),
    ),
  }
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
      provide: { [AUTH_SESSION]: session, [API_CLIENTS]: { auth } as unknown as OpsApiClients },
    },
    attachTo: document.body,
  })
  return {
    wrapper,
    router,
    session,
    auth,
    phone: wrapper.find('.login-page__phone input'),
    code: wrapper.find('.login-page__code-input input'),
    send: wrapper.find('.login-page__send'),
    submit: () => wrapper.find('form').trigger('submit'),
  }
}

async function settle() {
  await flushPromises()
  vi.advanceTimersByTime(200)
  await flushPromises()
}

describe('运营后台 LoginPage', () => {
  beforeEach(() => {
    vi.useFakeTimers({ shouldAdvanceTime: true })
  })
  afterEach(() => {
    vi.useRealTimers()
    document.body.innerHTML = ''
  })

  it('标题是运营后台', async () => {
    const { wrapper } = await mountPage()
    expect(wrapper.find('.login-page__title').text()).toBe(t('common.app.ops_title'))
  })

  it('手机号格式不对时不发验证码', async () => {
    const { wrapper, auth, phone, send } = await mountPage()
    await phone.setValue('12345')
    await send.trigger('click')
    await settle()

    expect(auth.sendOperatorSmsCode).not.toHaveBeenCalled()
    expect(wrapper.text()).toContain(t('ui.auth.login.phone_invalid'))
  })

  it('经运营入口发送验证码并开始倒计时', async () => {
    const { wrapper, auth, phone, send } = await mountPage()
    await phone.setValue(' 13800138000 ')
    await send.trigger('click')
    await settle()

    expect(auth.sendOperatorSmsCode).toHaveBeenCalledWith({ phone: '13800138000' })
    expect(wrapper.find('.login-page__notice').text()).toBe(
      t('ui.auth.login.code_sent', { minutes: 5 }),
    )
    expect(send.attributes('disabled')).toBeDefined()
  })

  it('登录成功后回到回跳地址', async () => {
    const { router, session, phone, code, submit } = await mountPage('/login?redirect=/accounts')
    await phone.setValue('13800138000')
    await code.setValue('123456')
    await submit()
    await settle()

    expect(session.signIn).toHaveBeenCalledWith('13800138000', '123456')
    expect(router.currentRoute.value.fullPath).toBe('/accounts')
  })

  it('回跳地址不是站内路径时回首页', async () => {
    const { router, phone, code, submit } = await mountPage('/login?redirect=//evil.example')
    await phone.setValue('13800138000')
    await code.setValue('123456')
    await submit()
    await settle()

    expect(router.currentRoute.value.fullPath).toBe('/')
  })

  it('验证码错误时提示并留在登录页', async () => {
    const { wrapper, router, session, phone, code, submit } = await mountPage()
    session.signIn.mockRejectedValueOnce(problem('auth.sms.code_invalid'))
    await phone.setValue('13800138000')
    await code.setValue('123456')
    await submit()
    await settle()

    expect(wrapper.find('.login-page__notice').text()).toBe(
      t('error.auth.sms.code_invalid', { traceId: 'trace-1' }),
    )
    expect(router.currentRoute.value.name).toBe('login')
  })

  it('验证码过期时清空已填的验证码', async () => {
    const { session, phone, code, submit } = await mountPage()
    session.signIn.mockRejectedValueOnce(problem('auth.sms.code_expired'))
    await phone.setValue('13800138000')
    await code.setValue('123456')
    await submit()
    await settle()

    expect((code.element as HTMLInputElement).value).toBe('')
  })

  it('网络故障提示网络异常', async () => {
    const { wrapper, session, phone, code, submit } = await mountPage()
    session.signIn.mockRejectedValueOnce(new TypeError('failed'))
    await phone.setValue('13800138000')
    await code.setValue('123456')
    await submit()
    await settle()

    expect(wrapper.find('.login-page__notice').text()).toBe(t('common.error.network'))
  })
})
