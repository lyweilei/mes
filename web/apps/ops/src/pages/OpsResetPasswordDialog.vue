<script setup lang="ts">
// 运营后台：忘记密码 / 首次设置密码——手机号 + 短信验证码重置，成功后该账号全部会话下线。
import { useCountdown } from '@mes/shared'
import { ElMessage } from 'element-plus'
import { reactive, ref, watch } from 'vue'
import { useI18n } from 'vue-i18n'

import { useApi } from '@/platform/context'
import { errorText } from '@/platform/errors'

const visible = defineModel<boolean>({ required: true })

const { t } = useI18n()
const api = useApi()
const countdown = useCountdown()
const form = reactive({ phone: '', code: '', newPassword: '' })
const sending = ref(false)
const submitting = ref(false)
const notice = ref<string | null>(null)

watch(visible, (open) => {
  if (open) {
    Object.assign(form, { phone: '', code: '', newPassword: '' })
    notice.value = null
  }
})

async function sendCode(): Promise<void> {
  if (!/^1\d{10}$/.test(form.phone.trim())) {
    notice.value = t('ui.auth.login.phone_invalid')
    return
  }
  sending.value = true
  notice.value = null
  try {
    const sent = await api.auth.sendOperatorSmsCode({ phone: form.phone.trim() })
    countdown.start(sent.resendAfterSeconds)
  } catch (error) {
    notice.value = errorText(error, t)
  } finally {
    sending.value = false
  }
}

async function submit(): Promise<void> {
  submitting.value = true
  notice.value = null
  try {
    await api.auth.resetOperatorPassword({
      phone: form.phone.trim(),
      code: form.code.trim(),
      newPassword: form.newPassword,
    })
    ElMessage.success(t('ui.auth.reset.done'))
    visible.value = false
  } catch (error) {
    notice.value = errorText(error, t)
  } finally {
    submitting.value = false
  }
}
</script>

<template>
  <el-dialog v-model="visible" :title="t('ui.auth.reset.title')" width="420px">
    <el-alert
      v-if="notice"
      class="ops-reset__notice"
      type="error"
      :title="notice"
      :closable="false"
      show-icon
    />
    <el-form label-position="top" @submit.prevent="submit">
      <el-form-item :label="t('ui.auth.login.phone')">
        <el-input v-model="form.phone" maxlength="11" inputmode="numeric" />
      </el-form-item>
      <el-form-item :label="t('ui.auth.login.code')">
        <div class="ops-reset__code">
          <el-input
            v-model="form.code"
            class="ops-reset__code-input"
            maxlength="6"
            inputmode="numeric"
          />
          <el-button :disabled="countdown.remaining.value > 0" :loading="sending" @click="sendCode">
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
          type="password"
          show-password
          maxlength="64"
          autocomplete="new-password"
        />
        <div class="ops-reset__hint">{{ t('ui.auth.reset.new_password_hint') }}</div>
      </el-form-item>
    </el-form>
    <template #footer>
      <el-button @click="visible = false">{{ t('common.action.cancel') }}</el-button>
      <el-button class="ops-reset__submit" type="primary" :loading="submitting" @click="submit">
        {{ t('ui.auth.reset.submit') }}
      </el-button>
    </template>
  </el-dialog>
</template>

<style scoped>
.ops-reset__notice {
  margin-bottom: 16px;
}

.ops-reset__code {
  display: flex;
  gap: 12px;
  width: 100%;
}

.ops-reset__code-input {
  flex: 1;
}

.ops-reset__hint {
  font-size: var(--el-font-size-small);
  color: var(--el-text-color-secondary);
}
</style>
