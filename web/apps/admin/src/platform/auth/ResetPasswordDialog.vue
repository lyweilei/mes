<script setup lang="ts">
// 忘记密码：手机号 + 短信验证码重置密码；成功后该账号的全部会话下线。
import { useCountdown } from '@mes/shared'
import { ElMessage } from 'element-plus'
import { reactive, ref, watch } from 'vue'
import { useI18n } from 'vue-i18n'

import { useApi } from '@/platform/api/api-clients'

import { loginErrorText } from './login-errors'

const visible = defineModel<boolean>({ required: true })

const { t } = useI18n()
const api = useApi()
const countdown = useCountdown()
const form = reactive({ phone: '', code: '', newPassword: '', factoryCode: '' })
const sending = ref(false)
const submitting = ref(false)
const notice = ref<string | null>(null)

watch(visible, (open) => {
  if (open) {
    Object.assign(form, { phone: '', code: '', newPassword: '', factoryCode: '' })
    notice.value = null
  }
})

const factory = () => (form.factoryCode.trim() ? { factoryCode: form.factoryCode.trim() } : {})

async function sendCode(): Promise<void> {
  if (!/^1\d{10}$/.test(form.phone.trim())) {
    notice.value = t('ui.auth.login.phone_invalid')
    return
  }
  sending.value = true
  notice.value = null
  try {
    const sent = await api.auth.sendSmsCode({ phone: form.phone.trim(), ...factory() })
    countdown.start(sent.resendAfterSeconds)
  } catch (error) {
    notice.value = loginErrorText(error, t)
  } finally {
    sending.value = false
  }
}

async function submit(): Promise<void> {
  submitting.value = true
  notice.value = null
  try {
    await api.auth.resetPassword({
      phone: form.phone.trim(),
      code: form.code.trim(),
      newPassword: form.newPassword,
      ...factory(),
    })
    ElMessage.success(t('ui.auth.reset.done'))
    visible.value = false
  } catch (error) {
    notice.value = loginErrorText(error, t)
  } finally {
    submitting.value = false
  }
}
</script>

<template>
  <el-dialog v-model="visible" :title="t('ui.auth.reset.title')" width="420px">
    <el-alert
      v-if="notice"
      class="reset-password__notice"
      type="error"
      :title="notice"
      :closable="false"
      show-icon
    />
    <el-form label-position="top" @submit.prevent="submit">
      <el-form-item :label="t('ui.auth.login.phone')">
        <el-input
          v-model="form.phone"
          class="reset-password__phone"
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
        <div class="reset-password__code">
          <el-input
            v-model="form.code"
            class="reset-password__code-input"
            maxlength="6"
            inputmode="numeric"
          />
          <el-button
            class="reset-password__send"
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
      <el-form-item :label="t('ui.auth.reset.new_password')">
        <el-input
          v-model="form.newPassword"
          class="reset-password__new"
          type="password"
          show-password
          maxlength="64"
          autocomplete="new-password"
        />
        <div class="reset-password__hint">{{ t('ui.auth.reset.new_password_hint') }}</div>
      </el-form-item>
    </el-form>
    <template #footer>
      <el-button @click="visible = false">{{ t('common.action.cancel') }}</el-button>
      <el-button
        class="reset-password__submit"
        type="primary"
        :loading="submitting"
        @click="submit"
      >
        {{ t('ui.auth.reset.submit') }}
      </el-button>
    </template>
  </el-dialog>
</template>

<style scoped>
.reset-password__notice {
  margin-bottom: 16px;
}

.reset-password__code {
  display: flex;
  gap: 12px;
  width: 100%;
}

.reset-password__code-input {
  flex: 1;
}

.reset-password__hint {
  font-size: var(--el-font-size-small);
  color: var(--el-text-color-secondary);
}
</style>
