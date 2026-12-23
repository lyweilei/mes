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
const tab = ref<'sms' | 'password' | 'wechat'>('sms')
const resetOpen = ref(false)
const sending = ref(false)
const submitting = ref(false)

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
    : t('ui.auth.login.send_code'),
)

// 改了输入就撤掉服务端返回的字段错误
watch(
  () => form.phone,
  () => (fieldErrors.phone = undefined),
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
  <div class="login-page">
    <el-card class="login-page__card" shadow="never">
      <h1 class="login-page__title">{{ t('common.app.admin_title') }}</h1>
      <p class="login-page__subtitle">{{ t('ui.auth.login.title') }}</p>
      <el-alert
        v-if="notice"
        class="login-page__notice"
        :type="notice.type"
        :title="notice.text"
        :closable="false"
        show-icon
      />
      <el-tabs v-model="tab" class="login-page__tabs" stretch>
        <el-tab-pane name="sms" :label="t('ui.auth.login.tab.sms')">
          <el-form
            ref="formRef"
            :model="form"
            :rules="rules"
            label-position="top"
            size="large"
            @submit.prevent="submit"
          >
            <el-form-item prop="phone" :label="t('ui.auth.login.phone')" :error="fieldErrors.phone">
              <el-input
                v-model="form.phone"
                class="login-page__phone"
                maxlength="11"
                inputmode="numeric"
                autocomplete="tel"
                :placeholder="t('ui.auth.login.phone_placeholder')"
              />
            </el-form-item>
            <el-form-item :label="t('ui.auth.login.factory_code')">
              <el-input
                v-model="form.factoryCode"
                class="login-page__factory-code"
                maxlength="32"
                :placeholder="t('ui.auth.login.factory_code_placeholder')"
              />
            </el-form-item>
            <el-form-item prop="code" :label="t('ui.auth.login.code')" :error="fieldErrors.code">
              <div class="login-page__code">
                <el-input
                  ref="codeInputRef"
                  v-model="form.code"
                  class="login-page__code-input"
                  maxlength="6"
                  inputmode="numeric"
                  autocomplete="one-time-code"
                  :placeholder="t('ui.auth.login.code_placeholder')"
                />
                <el-button
                  class="login-page__send"
                  :disabled="countdown.remaining.value > 0"
                  :loading="sending"
                  @click="sendCode"
                >
                  {{ sendLabel }}
                </el-button>
              </div>
            </el-form-item>
            <el-button
              class="login-page__submit"
              type="primary"
              size="large"
              native-type="submit"
              :loading="submitting"
            >
              {{ t('ui.auth.login.submit') }}
            </el-button>
          </el-form>
        </el-tab-pane>
        <el-tab-pane name="password" :label="t('ui.auth.login.tab.password')">
          <password-login-form @success="enter" @forgot="resetOpen = true" />
        </el-tab-pane>
        <el-tab-pane name="wechat" :label="t('ui.auth.login.tab.wechat')" lazy>
          <wechat-login-panel />
        </el-tab-pane>
      </el-tabs>
    </el-card>
    <reset-password-dialog v-model="resetOpen" />
  </div>
</template>

<style scoped>
.login-page {
  display: flex;
  align-items: center;
  justify-content: center;
  min-height: 100vh;
  background-color: var(--el-bg-color-page);
}

.login-page__card {
  width: 400px;
}

.login-page__title {
  margin: 0;
  font-size: var(--el-font-size-extra-large);
  font-weight: 600;
  color: var(--el-text-color-primary);
  text-align: center;
}

.login-page__subtitle {
  margin: 8px 0 24px;
  font-size: var(--el-font-size-base);
  color: var(--el-text-color-secondary);
  text-align: center;
}

.login-page__notice {
  margin-bottom: 16px;
}

.login-page__code {
  display: flex;
  gap: 12px;
  width: 100%;
}

.login-page__code-input {
  flex: 1;
}

.login-page__send {
  min-width: 132px;
}

.login-page__submit {
  width: 100%;
  margin-top: 8px;
}
</style>
