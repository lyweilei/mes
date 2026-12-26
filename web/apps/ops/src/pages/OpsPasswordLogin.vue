<script setup lang="ts">
// 运营后台：手机号 + 密码登录。
import { Hide, View } from '@element-plus/icons-vue'
import { reactive, ref } from 'vue'
import { useI18n } from 'vue-i18n'

import { useAuthSession } from '@/platform/context'
import { errorText } from '@/platform/errors'

import LoginAgreement from '@mes/shared/login/LoginAgreement.vue'
import LoginPhoneInput from '@mes/shared/login/LoginPhoneInput.vue'

const phone = defineModel<string>('phone', { required: true })
const agreement = ref<InstanceType<typeof LoginAgreement>>()
const agreed = defineModel<boolean>('agreed', { required: true })
const visible = ref(false)
const emit = defineEmits<{ success: []; forgot: []; error: [message: string] }>()

const { t } = useI18n()
const session = useAuthSession()
const form = reactive({ password: '' })
const fieldErrors = reactive({ phone: '', password: '' })
const submitting = ref(false)

async function submit(): Promise<void> {
  if (submitting.value) return
  fieldErrors.phone = /^1\d{10}$/.test(phone.value.trim()) ? '' : t('ui.auth.login.phone_invalid')
  fieldErrors.password = form.password ? '' : t('ui.auth.login.password_invalid')
  if (fieldErrors.phone || fieldErrors.password) return
  if (!agreement.value?.ensureAgreed()) return
  submitting.value = true
  try {
    await session.signInWithPassword(phone.value.trim(), form.password)
    emit('success')
  } catch (error) {
    emit('error', errorText(error, t))
    form.password = ''
  } finally {
    submitting.value = false
  }
}
</script>

<template>
  <el-form @submit.prevent="submit">
    <el-form-item :error="fieldErrors.phone">
      <login-phone-input
        v-model="phone"
        class="ops-password__phone"
        @update:model-value="fieldErrors.phone = ''"
      />
    </el-form-item>
    <el-form-item :error="fieldErrors.password">
      <el-input
        v-model="form.password"
        @input="fieldErrors.password = ''"
        class="ops-password__password"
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
    <login-agreement ref="agreement" v-model="agreed" @confirm="submit" />
    <el-button
      class="ops-password__submit"
      type="primary"
      size="large"
      native-type="submit"
      :loading="submitting"
    >
      {{ t('ui.auth.login.submit') }}
    </el-button>
    <el-button link type="primary" @click="emit('forgot')">{{
      t('ui.auth.login.forgot_password')
    }}</el-button>
  </el-form>
</template>
