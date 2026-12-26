<script setup lang="ts">
import { isProblemDetails, type ProblemDetails } from '@mes/api-client'
import { useCountdown } from '@mes/shared'
import type { FormInstance, FormItemRule, FormRules, InputInstance } from 'element-plus'
import { computed, nextTick, reactive, ref, watch } from 'vue'
import { useI18n } from 'vue-i18n'
import { useRoute, useRouter } from 'vue-router'

import { useApi } from '@/platform/api/api-clients'
import { safeRedirect } from '@/router/auth-guard'

import { useAuthSession } from './auth-context'
import brandLogo from '@mes/shared/login/login-logo.png'
import loginFeatures from '@mes/shared/login/login-features.png'
import LoginAgreement from '@mes/shared/login/LoginAgreement.vue'
import LoginPhoneInput from '@mes/shared/login/LoginPhoneInput.vue'
import LoginToast from '@mes/shared/login/LoginToast.vue'
import PasswordLoginForm from './PasswordLoginForm.vue'
import ResetPasswordDialog from './ResetPasswordDialog.vue'
import WechatLoginPanel from './WechatLoginPanel.vue'

/** 中国大陆手机号（与后端 PhoneNumber 一致）与 6 位数字验证码（PRD F-A01） */
const PHONE_PATTERN = /^1\d{10}$/
const CODE_PATTERN = /^\d{6}$/
/** 这些错误说明已填的验证码作废，清空后让用户重新获取 */
const CODE_DISCARDED = new Set(['auth.sms.code_expired', 'auth.sms.attempts_exceeded'])

type Field = 'phone' | 'code'

const { t } = useI18n()
const route = useRoute()
const router = useRouter()
const session = useAuthSession()
const api = useApi()
const countdown = useCountdown()

const formRef = ref<FormInstance>()
const codeInputRef = ref<InputInstance>()
const form = reactive({ phone: '', code: '', factoryCode: '' })
const fieldErrors = reactive<Partial<Record<Field, string>>>({})
const notice = ref<{ type: 'success' | 'error'; text: string } | null>(null)
const tab = ref<'sms' | 'wechat'>('sms')
const passwordMode = ref(false)
const showFactory = ref(false)
const firstLogin = ref(false)
const agreement = ref<InstanceType<typeof LoginAgreement>>()
const agreed = ref(false)
const resetOpen = ref(false)
const sending = ref(false)
const submitting = ref(false)

watch([tab, passwordMode, firstLogin, resetOpen], () => (notice.value = null))

function showLoginError(text: string): void {
  notice.value = { type: 'error', text }
}

function patternRule(pattern: RegExp, messageKey: string): FormItemRule {
  return {
    trigger: 'blur',
    validator: (_rule, value: string, callback) =>
      pattern.test(value.trim()) ? callback() : callback(new Error(t(messageKey))),
  }
}

const rules: FormRules = {
  phone: [patternRule(PHONE_PATTERN, 'ui.auth.login.phone_invalid')],
  code: [patternRule(CODE_PATTERN, 'ui.auth.login.code_invalid')],
}

const sendLabel = computed(() =>
  countdown.remaining.value > 0
    ? t('ui.auth.login.resend_after', { seconds: countdown.remaining.value })
    : t('ui.auth.login.send_sms'),
)

// 改了输入就撤掉服务端返回的字段错误
watch(
  () => form.phone,
  () => {
    fieldErrors.phone = undefined
    form.factoryCode = ''
    showFactory.value = false
  },
)
watch(
  () => form.code,
  () => (fieldErrors.code = undefined),
)

function problemText(problem: ProblemDetails): string {
  return t(problem.messageKey, { ...problem.args, traceId: problem.traceId })
}

function showError(error: unknown): void {
  if (!isProblemDetails(error)) {
    // fetch 的网络故障是 TypeError；其余（网关异常、令牌端点协议错误）统一提示稍后再试
    const key = error instanceof TypeError ? 'common.error.network' : 'common.error.unexpected'
    notice.value = { type: 'error', text: t(key) }
    return
  }

  if (error.code === 'auth.login.factory_required') {
    showFactory.value = true
  }
  if (error.code === 'auth.sms.rate_limited' && typeof error.args?.seconds === 'number') {
    countdown.start(error.args.seconds)
  }
  if (CODE_DISCARDED.has(error.code)) {
    form.code = ''
  }

  const fieldLevel = (error.errors ?? []).filter(
    (e): e is typeof e & { field: Field } => e.field === 'phone' || e.field === 'code',
  )
  for (const e of fieldLevel) {
    fieldErrors[e.field] = t(e.messageKey, e.args ?? {})
  }
  notice.value = fieldLevel.length > 0 ? null : { type: 'error', text: problemText(error) }
}

async function sendCode(): Promise<void> {
  const valid = await formRef.value?.validateField('phone').catch(() => false)
  if (valid === false) {
    return
  }
  sending.value = true
  notice.value = null
  try {
    const factoryCode = form.factoryCode.trim()
    const sent = await api.auth.sendSmsCode({
      phone: form.phone.trim(),
      ...(factoryCode ? { factoryCode } : {}),
    })
    countdown.start(sent.resendAfterSeconds)
    notice.value = {
      type: 'success',
      text: t('ui.auth.login.code_sent', { minutes: Math.ceil(sent.expiresInSeconds / 60) }),
    }
    await nextTick()
    codeInputRef.value?.focus()
  } catch (error) {
    showError(error)
  } finally {
    sending.value = false
  }
}

async function enter(): Promise<void> {
  await router.replace(safeRedirect(route.query.redirect))
}

async function submit(): Promise<void> {
  const valid = await formRef.value?.validate().catch(() => false)
  if (valid === false || submitting.value) {
    return
  }
  if (!agreement.value?.ensureAgreed()) return
  submitting.value = true
  notice.value = null
  try {
    const factoryCode = form.factoryCode.trim()
    if (factoryCode) {
      await session.signIn(form.phone.trim(), form.code.trim(), factoryCode)
    } else {
      await session.signIn(form.phone.trim(), form.code.trim())
    }
    await enter()
  } catch (error) {
    showError(error)
  } finally {
    submitting.value = false
  }
}
</script>

<template>
  <main class="login-page">
    <login-toast v-model="notice" />
    <img class="brand" :src="brandLogo" :alt="t('ui.auth.login.brand')" />
    <div class="layout">
      <img class="features" :src="loginFeatures" :alt="t('ui.auth.login.features')" />
      <section class="card">
        <h1>{{ t('ui.auth.login.welcome') }}</h1>
        <div v-if="firstLogin" class="tw:relative">
          <el-tabs model-value="first">
            <el-tab-pane name="first" :label="t('ui.auth.login.first')">
              <password-login-form
                v-model:phone="form.phone"
                v-model:agreed="agreed"
                first-login
                @success="enter"
                @error="showLoginError"
              />
            </el-tab-pane>
          </el-tabs>
          <el-button
            class="tw:absolute! tw:right-0 tw:top-[10px]"
            link
            @click="firstLogin = false"
            >{{ t('ui.auth.login.back') }}</el-button
          >
        </div>
        <el-tabs v-else v-model="tab">
          <el-tab-pane name="sms" :label="t('ui.auth.login.mobile')">
            <password-login-form
              v-if="passwordMode"
              v-model:phone="form.phone"
              v-model:agreed="agreed"
              @success="enter"
              @error="showLoginError"
              @forgot="resetOpen = true"
            />
            <el-form v-else ref="formRef" :model="form" :rules="rules" @submit.prevent="submit">
              <el-form-item prop="phone" :error="fieldErrors.phone">
                <login-phone-input v-model="form.phone" class="login-page__phone" />
              </el-form-item>
              <el-form-item v-if="showFactory" :label="t('ui.auth.login.factory_code')">
                <el-input
                  v-model="form.factoryCode"
                  class="login-page__factory-code"
                  maxlength="32"
                  :placeholder="t('ui.auth.login.factory_code_placeholder')"
                />
              </el-form-item>
              <el-form-item prop="code" :error="fieldErrors.code">
                <el-input
                  ref="codeInputRef"
                  v-model="form.code"
                  class="login-page__code-input"
                  maxlength="6"
                  inputmode="numeric"
                  autocomplete="one-time-code"
                  :aria-label="t('ui.auth.login.code')"
                  :placeholder="t('ui.auth.login.sms_placeholder')"
                >
                  <template #prefix><span aria-hidden="true" class="digits">123</span></template>
                  <template #suffix>
                    <el-button
                      class="login-page__send"
                      type="primary"
                      link
                      :disabled="countdown.remaining.value > 0"
                      :loading="sending"
                      @click="sendCode"
                      >{{ sendLabel }}</el-button
                    >
                  </template>
                </el-input>
              </el-form-item>
              <login-agreement ref="agreement" v-model="agreed" @confirm="submit" />
              <el-button
                class="login-page__submit"
                type="primary"
                native-type="submit"
                :loading="submitting"
                >{{ t('ui.auth.login.submit') }}</el-button
              >
            </el-form>
            <button class="switch" type="button" @click="passwordMode = !passwordMode">
              {{ t(passwordMode ? 'ui.auth.login.use_sms' : 'ui.auth.login.use_password') }}
            </button>
            <button class="first" type="button" @click="firstLogin = true">
              <svg viewBox="0 0 16 16" aria-hidden="true">
                <path d="M3 6V2h9l2 2v10H3v-4M1 8h9M7 5l3 3-3 3" />
              </svg>
              {{ t('ui.auth.login.first') }}
            </button>
          </el-tab-pane>
          <el-tab-pane name="wechat" :label="t('ui.auth.login.scan')" lazy>
            <wechat-login-panel
              v-if="tab === 'wechat'"
              @error="tab === 'wechat' && showLoginError($event)"
            />
          </el-tab-pane>
        </el-tabs>
      </section>
    </div>
    <reset-password-dialog v-model="resetOpen" />
  </main>
</template>

<style scoped src="@mes/shared/login/login-page.css"></style>
