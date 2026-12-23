<script setup lang="ts">
// 修改密码：已设置过密码须提供当前密码；从未设置过（只用验证码登录）则留空当前密码即可首次设置。
import { ElMessage } from 'element-plus'
import { reactive, ref } from 'vue'
import { useI18n } from 'vue-i18n'

import { useApi } from '@/platform/context'
import { errorText } from '@/platform/errors'

const { t } = useI18n()
const api = useApi()
const form = reactive({ currentPassword: '', newPassword: '', confirm: '' })
const saving = ref(false)
const notice = ref<string | null>(null)

async function save(): Promise<void> {
  if (form.newPassword !== form.confirm) {
    notice.value = t('ui.auth.password.mismatch')
    return
  }
  saving.value = true
  notice.value = null
  try {
    await api.auth.setOperatorPassword({
      currentPassword: form.currentPassword || null,
      newPassword: form.newPassword,
    })
    Object.assign(form, { currentPassword: '', newPassword: '', confirm: '' })
    ElMessage.success(t('ui.auth.password.saved'))
  } catch (error) {
    notice.value = errorText(error, t)
  } finally {
    saving.value = false
  }
}
</script>

<template>
  <el-card :header="t('ui.auth.password.title')" class="password-page">
    <el-alert
      v-if="notice"
      class="password-page__notice"
      type="error"
      :title="notice"
      :closable="false"
      show-icon
    />
    <el-form label-position="top" @submit.prevent="save">
      <el-form-item :label="t('ui.auth.password.current')">
        <el-input
          v-model="form.currentPassword"
          class="password-page__current"
          type="password"
          show-password
          maxlength="64"
          autocomplete="current-password"
        />
      </el-form-item>
      <el-form-item :label="t('ui.auth.reset.new_password')">
        <el-input
          v-model="form.newPassword"
          class="password-page__new"
          type="password"
          show-password
          maxlength="64"
          autocomplete="new-password"
        />
        <div class="password-page__hint">{{ t('ui.auth.reset.new_password_hint') }}</div>
      </el-form-item>
      <el-form-item :label="t('ui.auth.password.confirm')">
        <el-input
          v-model="form.confirm"
          class="password-page__confirm"
          type="password"
          show-password
          maxlength="64"
          autocomplete="new-password"
        />
      </el-form-item>
      <el-button
        class="password-page__submit"
        type="primary"
        native-type="submit"
        :loading="saving"
      >
        {{ t('ui.auth.password.change') }}
      </el-button>
    </el-form>
  </el-card>
</template>

<style scoped>
.password-page {
  max-width: 480px;
}

.password-page__notice {
  margin-bottom: 16px;
}

.password-page__hint {
  font-size: var(--el-font-size-small);
  color: var(--el-text-color-secondary);
}
</style>
