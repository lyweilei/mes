<script setup lang="ts">
// 手机号 + 密码登录（PRD F-A01）。手机号属于多个工厂时服务端返回 auth.login.factory_required，此时填写工厂代码再登录。
import { isProblemDetails } from '@mes/api-client'
import { reactive, ref } from 'vue'
import { useI18n } from 'vue-i18n'

import { loginErrorText } from './login-errors'
import { useAuthSession } from './auth-context'

const PHONE_PATTERN = /^1\d{10}$/

const emit = defineEmits<{ success: []; forgot: [] }>()

const { t } = useI18n()
const session = useAuthSession()
const form = reactive({ phone: '', password: '', factoryCode: '' })
const submitting = ref(false)
const notice = ref<string | null>(null)

async function submit(): Promise<void> {
  if (submitting.value) {
    return
  }
  if (!PHONE_PATTERN.test(form.phone.trim())) {
    notice.value = t('ui.auth.login.phone_invalid')
    return
  }
  if (!form.password) {
    notice.value = t('ui.auth.login.password_invalid')
    return
  }
  submitting.value = true
  notice.value = null
  try {
    const factoryCode = form.factoryCode.trim()
    await (factoryCode
      ? session.signInWithPassword(form.phone.trim(), form.password, factoryCode)
      : session.signInWithPassword(form.phone.trim(), form.password))
    emit('success')
  } catch (error) {
    notice.value = loginErrorText(error, t)
    if (isProblemDetails(error) && error.code === 'auth.password.invalid') {
      form.password = ''
    }
  } finally {
    submitting.value = false
  }
}
</script>

<template>
  <el-form label-position="top" size="large" @submit.prevent="submit">
    <el-alert
      v-if="notice"
      class="password-login__notice"
      type="error"
      :title="notice"
      :closable="false"
      show-icon
    />
    <el-form-item :label="t('ui.auth.login.phone')">
      <el-input
        v-model="form.phone"
        class="password-login__phone"
        maxlength="11"
        inputmode="numeric"
        autocomplete="tel"
        :placeholder="t('ui.auth.login.phone_placeholder')"
      />
    </el-form-item>
    <el-form-item :label="t('ui.auth.login.password')">
      <el-input
        v-model="form.password"
        class="password-login__password"
        type="password"
        show-password
        maxlength="64"
        autocomplete="current-password"
        :placeholder="t('ui.auth.login.password_placeholder')"
      />
    </el-form-item>
    <el-form-item :label="t('ui.auth.login.factory_code')">
      <el-input
        v-model="form.factoryCode"
        class="password-login__factory-code"
        maxlength="32"
        :placeholder="t('ui.auth.login.factory_code_placeholder')"
      />
    </el-form-item>
    <el-button
      class="password-login__submit"
      type="primary"
      size="large"
      native-type="submit"
      :loading="submitting"
    >
      {{ t('ui.auth.login.submit') }}
    </el-button>
    <el-button class="password-login__forgot" link type="primary" @click="emit('forgot')">
      {{ t('ui.auth.login.forgot_password') }}
    </el-button>
  </el-form>
</template>

<style scoped>
.password-login__notice {
  margin-bottom: 16px;
}
</style>
