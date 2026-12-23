<script setup lang="ts">
// 运营后台：手机号 + 密码登录。
import { reactive, ref } from 'vue'
import { useI18n } from 'vue-i18n'

import { useAuthSession } from '@/platform/context'
import { errorText } from '@/platform/errors'

const emit = defineEmits<{ success: []; forgot: [] }>()

const { t } = useI18n()
const session = useAuthSession()
const form = reactive({ phone: '', password: '' })
const submitting = ref(false)
const notice = ref<string | null>(null)

async function submit(): Promise<void> {
  if (!/^1\d{10}$/.test(form.phone.trim())) {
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
    await session.signInWithPassword(form.phone.trim(), form.password)
    emit('success')
  } catch (error) {
    notice.value = errorText(error, t)
    form.password = ''
  } finally {
    submitting.value = false
  }
}
</script>

<template>
  <el-form label-position="top" size="large" @submit.prevent="submit">
    <el-alert
      v-if="notice"
      class="ops-password__notice"
      type="error"
      :title="notice"
      :closable="false"
      show-icon
    />
    <el-form-item :label="t('ui.auth.login.phone')">
      <el-input
        v-model="form.phone"
        class="ops-password__phone"
        maxlength="11"
        inputmode="numeric"
        autocomplete="tel"
      />
    </el-form-item>
    <el-form-item :label="t('ui.auth.login.password')">
      <el-input
        v-model="form.password"
        class="ops-password__password"
        type="password"
        show-password
        maxlength="64"
        autocomplete="current-password"
      />
    </el-form-item>
    <el-button
      class="ops-password__submit"
      type="primary"
      size="large"
      native-type="submit"
      :loading="submitting"
    >
      {{ t('ui.auth.login.submit') }}
    </el-button>
    <el-button class="ops-password__forgot" link type="primary" @click="emit('forgot')">
      {{ t('ui.auth.login.forgot_password') }}
    </el-button>
  </el-form>
</template>

<style scoped>
.ops-password__notice {
  margin-bottom: 16px;
}
</style>
