<script setup lang="ts">
// 登录密码：登录后自行设置；已设置过则须提供当前密码（也可用「忘记密码」经验证码重置）。
import { ElMessage } from 'element-plus'
import { reactive, ref } from 'vue'
import { useI18n } from 'vue-i18n'

import { useApi } from '@/platform/api/api-clients'
import { loginErrorText } from '@/platform/auth/login-errors'

const { t } = useI18n()
const api = useApi()
const form = reactive({ currentPassword: '', newPassword: '' })
const saving = ref(false)
const notice = ref<string | null>(null)

async function save(): Promise<void> {
  saving.value = true
  notice.value = null
  try {
    await api.auth.setPassword({
      currentPassword: form.currentPassword || null,
      newPassword: form.newPassword,
    })
    form.currentPassword = ''
    form.newPassword = ''
    ElMessage.success(t('ui.auth.password.saved'))
  } catch (error) {
    notice.value = loginErrorText(error, t)
  } finally {
    saving.value = false
  }
}
</script>

<template>
  <el-card :header="t('ui.auth.password.title')" class="set-password">
    <el-alert
      v-if="notice"
      class="set-password__notice"
      type="error"
      :title="notice"
      :closable="false"
      show-icon
    />
    <el-form label-position="top" @submit.prevent="save">
      <el-form-item :label="t('ui.auth.password.current')">
        <el-input
          v-model="form.currentPassword"
          class="set-password__current"
          type="password"
          show-password
          maxlength="64"
          autocomplete="current-password"
        />
      </el-form-item>
      <el-form-item :label="t('ui.auth.reset.new_password')">
        <el-input
          v-model="form.newPassword"
          class="set-password__new"
          type="password"
          show-password
          maxlength="64"
          autocomplete="new-password"
        />
        <div class="set-password__hint">{{ t('ui.auth.reset.new_password_hint') }}</div>
      </el-form-item>
      <el-button class="set-password__submit" type="primary" native-type="submit" :loading="saving">
        {{ t('ui.auth.password.set') }}
      </el-button>
    </el-form>
  </el-card>
</template>

<style scoped>
.set-password__notice {
  margin-bottom: 16px;
}

.set-password__hint {
  font-size: var(--el-font-size-small);
  color: var(--el-text-color-secondary);
}
</style>
