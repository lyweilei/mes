<script setup lang="ts">
// 手机号 + 密码登录（PRD F-A01）。手机号属于多个工厂时服务端返回 auth.login.factory_required，此时填写工厂代码再登录。
import { Hide, OfficeBuilding, User, View } from '@element-plus/icons-vue'
import { isProblemDetails } from '@mes/api-client'
import { reactive, ref } from 'vue'
import { useI18n } from 'vue-i18n'

import { loginErrorText } from './login-errors'
import { useAuthSession } from './auth-context'
import LoginAgreement from '@mes/shared/login/LoginAgreement.vue'
import LoginPhoneInput from '@mes/shared/login/LoginPhoneInput.vue'

const PHONE_PATTERN = /^1\d{10}$/

const props = defineProps<{ firstLogin?: boolean }>()
const emit = defineEmits<{ success: []; forgot: []; error: [message: string] }>()

const { t } = useI18n()
const session = useAuthSession()
const phone = defineModel<string>('phone', { required: true })
const agreement = ref<InstanceType<typeof LoginAgreement>>()
const agreed = defineModel<boolean>('agreed', { required: true })
const showFactory = ref(false)
const visible = ref(false)
const form = reactive({ password: '', factoryCode: '' })
const fieldErrors = reactive({ phone: '', password: '', factoryCode: '' })
const submitting = ref(false)

function resetFactory(): void {
  fieldErrors.phone = ''
  showFactory.value = false
  form.factoryCode = ''
}

async function submit(): Promise<void> {
  if (submitting.value) {
    return
  }
  fieldErrors.factoryCode =
    props.firstLogin && !form.factoryCode.trim() ? t('ui.auth.login.enter_factory') : ''
  fieldErrors.phone = PHONE_PATTERN.test(phone.value.trim()) ? '' : t('ui.auth.login.phone_invalid')
  fieldErrors.password = form.password ? '' : t('ui.auth.login.password_invalid')
  if (fieldErrors.factoryCode || fieldErrors.phone || fieldErrors.password) return
  if (!agreement.value?.ensureAgreed()) return
  submitting.value = true
  try {
    const factoryCode = form.factoryCode.trim()
    await (factoryCode
      ? session.signInWithPassword(phone.value.trim(), form.password, factoryCode)
      : session.signInWithPassword(phone.value.trim(), form.password))
    emit('success')
  } catch (error) {
    emit('error', loginErrorText(error, t))
    if (isProblemDetails(error) && error.code === 'auth.login.factory_required') {
      showFactory.value = true
    }
    if (isProblemDetails(error) && error.code === 'auth.password.invalid') {
      form.password = ''
    }
  } finally {
    submitting.value = false
  }
}
</script>

<template>
  <el-form @submit.prevent="submit">
    <el-form-item v-if="firstLogin" :error="fieldErrors.factoryCode">
      <el-input
        v-model="form.factoryCode"
        @input="fieldErrors.factoryCode = ''"
        maxlength="32"
        :prefix-icon="OfficeBuilding"
        :aria-label="t('ui.auth.login.factory_code')"
        :placeholder="t('ui.auth.login.enter_factory')"
      />
    </el-form-item>
    <el-form-item :error="fieldErrors.phone">
      <el-input
        v-if="firstLogin"
        v-model="phone"
        @input="fieldErrors.phone = ''"
        maxlength="11"
        inputmode="tel"
        autocomplete="username"
        :prefix-icon="User"
        :placeholder="t('ui.auth.login.enter_account')"
        :aria-label="t('ui.auth.login.enter_account')"
      />
      <login-phone-input
        v-else
        v-model="phone"
        class="password-login__phone"
        @update:model-value="resetFactory"
      />
    </el-form-item>
    <el-form-item :error="fieldErrors.password">
      <el-input
        v-model="form.password"
        @input="fieldErrors.password = ''"
        class="password-login__password"
        :type="visible ? 'text' : 'password'"
        maxlength="64"
        autocomplete="current-password"
        :aria-label="t('ui.auth.login.password')"
        :placeholder="t('ui.auth.login.password_placeholder')"
      >
        <template #prefix>
          <svg
            class="tw:w-[20px] tw:fill-none tw:stroke-current tw:text-[#999]"
            viewBox="0 0 20 20"
            stroke-width="1.8"
            aria-hidden="true"
          >
            <path d="M4 8V7a6 6 0 0 1 12 0v1M3 9h14v5a5 5 0 0 1-5 5H8a5 5 0 0 1-5-5zM10 11v5" />
          </svg>
        </template>
        <template #suffix>
          <button
            type="button"
            class="tw:flex tw:cursor-pointer tw:border-0 tw:bg-transparent tw:p-0 tw:text-[#999]"
            :aria-label="t(visible ? 'ui.auth.login.hide_password' : 'ui.auth.login.show_password')"
            @mousedown.prevent
            @click="visible = !visible"
          >
            <el-icon :size="16"><component :is="visible ? View : Hide" /></el-icon>
          </button>
        </template>
      </el-input>
    </el-form-item>
    <el-form-item v-if="showFactory && !firstLogin">
      <el-input
        v-model="form.factoryCode"
        class="password-login__factory-code"
        maxlength="32"
        :aria-label="t('ui.auth.login.factory_code')"
        :placeholder="t('ui.auth.login.factory_code_placeholder')"
      />
    </el-form-item>
    <login-agreement ref="agreement" v-model="agreed" @confirm="submit" />
    <el-button
      class="password-login__submit"
      type="primary"
      size="large"
      native-type="submit"
      :loading="submitting"
    >
      {{ t('ui.auth.login.submit') }}
    </el-button>
    <el-button
      v-if="!firstLogin"
      class="password-login__forgot"
      link
      type="primary"
      @click="emit('forgot')"
      >{{ t('ui.auth.login.forgot_password') }}</el-button
    >
  </el-form>
</template>

<style scoped>
@reference '../../app/styles/index.css';

.password-login__forgot {
  @apply tw:absolute tw:bottom-[2px] tw:left-0;
}
</style>
