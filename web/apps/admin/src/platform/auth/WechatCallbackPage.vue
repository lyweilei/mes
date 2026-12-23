<script setup lang="ts">
// 微信扫码回调页（/login/wechat?code=…&state=…）：用 code + state 登录；该微信还没绑定账号时，
// 让用户用手机号 + 验证码完成绑定（之后即可直接扫码登录）。
import { isProblemDetails } from '@mes/api-client'
import { useCountdown } from '@mes/shared'
import { onMounted, reactive, ref } from 'vue'
import { useI18n } from 'vue-i18n'
import { useRoute, useRouter } from 'vue-router'

import { useApi } from '@/platform/api/api-clients'
import { safeRedirect } from '@/router/auth-guard'

import { useAuthSession } from './auth-context'
import { loginErrorText } from './login-errors'

const { t } = useI18n()
const route = useRoute()
const router = useRouter()
const session = useAuthSession()
const api = useApi()
const countdown = useCountdown()

const processing = ref(true)
const notice = ref<string | null>(null)
const bindTicket = ref<string | null>(null)
/** 扫码命中多个工厂时为 true：只需补充工厂代码即可继续 */
const needFactory = ref(false)
const form = reactive({ phone: '', code: '', factoryCode: '' })
const sending = ref(false)
const submitting = ref(false)

const query = (name: string): string => {
  const value = route.query[name]
  return typeof value === 'string' ? value : ''
}
const factory = () => form.factoryCode.trim() || undefined

async function enter(): Promise<void> {
  await router.replace(safeRedirect(route.query.redirect))
}

async function login(): Promise<void> {
  processing.value = true
  notice.value = null
  try {
    await session.signInWithWechat(query('code'), query('state'), factory())
    await enter()
  } catch (error) {
    if (isProblemDetails(error) && error.code === 'auth.wechat.not_bound') {
      bindTicket.value = String(error.args?.bindTicket ?? '')
    } else if (isProblemDetails(error) && error.code === 'auth.login.factory_required') {
      bindTicket.value = String(error.args?.bindTicket ?? '')
      needFactory.value = true
    } else {
      notice.value = loginErrorText(error, t)
    }
  } finally {
    processing.value = false
  }
}

async function continueWithFactory(): Promise<void> {
  submitting.value = true
  notice.value = null
  try {
    await session.continueWechat(bindTicket.value ?? '', form.factoryCode.trim())
    await enter()
  } catch (error) {
    notice.value = loginErrorText(error, t)
  } finally {
    submitting.value = false
  }
}

async function sendCode(): Promise<void> {
  sending.value = true
  notice.value = null
  try {
    const sent = await api.auth.sendSmsCode({
      phone: form.phone.trim(),
      ...(factory() ? { factoryCode: factory() } : {}),
    })
    countdown.start(sent.resendAfterSeconds)
  } catch (error) {
    notice.value = loginErrorText(error, t)
  } finally {
    sending.value = false
  }
}

async function bind(): Promise<void> {
  submitting.value = true
  notice.value = null
  try {
    await session.bindWechat(bindTicket.value ?? '', form.phone.trim(), form.code.trim(), factory())
    await enter()
  } catch (error) {
    notice.value = loginErrorText(error, t)
  } finally {
    submitting.value = false
  }
}

onMounted(login)
</script>

<template>
  <div class="wechat-callback">
    <el-card class="wechat-callback__card" shadow="never">
      <h1 class="wechat-callback__title">{{ t('common.app.admin_title') }}</h1>
      <el-alert
        v-if="notice"
        class="wechat-callback__notice"
        type="error"
        :title="notice"
        :closable="false"
        show-icon
      />
      <p v-if="processing" class="wechat-callback__hint">{{ t('ui.auth.wechat.processing') }}</p>
      <el-form
        v-else-if="needFactory"
        label-position="top"
        size="large"
        @submit.prevent="continueWithFactory"
      >
        <p class="wechat-callback__hint">{{ t('ui.auth.wechat.factory_hint') }}</p>
        <el-form-item :label="t('ui.auth.login.factory_code')">
          <el-input
            v-model="form.factoryCode"
            class="wechat-callback__factory"
            maxlength="32"
            :placeholder="t('ui.auth.login.factory_code_placeholder')"
          />
        </el-form-item>
        <el-button
          class="wechat-callback__continue"
          type="primary"
          size="large"
          native-type="submit"
          :loading="submitting"
        >
          {{ t('ui.auth.login.submit') }}
        </el-button>
      </el-form>
      <el-form v-else-if="bindTicket" label-position="top" size="large" @submit.prevent="bind">
        <p class="wechat-callback__hint">{{ t('ui.auth.wechat.bind_hint') }}</p>
        <el-form-item :label="t('ui.auth.login.phone')">
          <el-input
            v-model="form.phone"
            class="wechat-callback__phone"
            maxlength="11"
            inputmode="numeric"
          />
        </el-form-item>
        <el-form-item :label="t('ui.auth.login.factory_code')">
          <el-input
            v-model="form.factoryCode"
            maxlength="32"
            :placeholder="t('ui.auth.login.factory_code_placeholder')"
          />
        </el-form-item>
        <el-form-item :label="t('ui.auth.login.code')">
          <div class="wechat-callback__code">
            <el-input
              v-model="form.code"
              class="wechat-callback__code-input"
              maxlength="6"
              inputmode="numeric"
            />
            <el-button
              class="wechat-callback__send"
              :disabled="countdown.remaining.value > 0"
              :loading="sending"
              @click="sendCode"
            >
              {{
                countdown.remaining.value > 0
                  ? t('ui.auth.login.resend_after', { seconds: countdown.remaining.value })
                  : t('ui.auth.login.send_code')
              }}
            </el-button>
          </div>
        </el-form-item>
        <el-button
          class="wechat-callback__submit"
          type="primary"
          size="large"
          native-type="submit"
          :loading="submitting"
        >
          {{ t('ui.auth.wechat.bind_submit') }}
        </el-button>
      </el-form>
      <el-button v-else link type="primary" @click="router.replace({ name: 'login' })">
        {{ t('ui.auth.wechat.retry') }}
      </el-button>
    </el-card>
  </div>
</template>

<style scoped>
.wechat-callback {
  display: flex;
  align-items: center;
  justify-content: center;
  min-height: 100vh;
  background-color: var(--el-bg-color-page);
}

.wechat-callback__card {
  width: 400px;
}

.wechat-callback__title {
  margin: 0 0 16px;
  font-size: var(--el-font-size-extra-large);
  text-align: center;
}

.wechat-callback__notice {
  margin-bottom: 16px;
}

.wechat-callback__hint {
  color: var(--el-text-color-secondary);
}

.wechat-callback__code {
  display: flex;
  gap: 12px;
  width: 100%;
}

.wechat-callback__code-input {
  flex: 1;
}
</style>
