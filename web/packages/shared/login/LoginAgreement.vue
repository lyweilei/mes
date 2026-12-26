<script setup lang="ts">
import { WarningFilled } from '@element-plus/icons-vue'
import { nextTick, ref } from 'vue'
import { useI18n } from 'vue-i18n'

const { t } = useI18n()
withDefaults(defineProps<{ checkboxId?: string }>(), { checkboxId: 'login-agree' })
const agreed = defineModel<boolean>({ required: true })
const emit = defineEmits<{ confirm: [] }>()
const open = ref(false)
const urls = {
  terms: import.meta.env.VITE_TERMS_URL || '/privacy/service',
  privacy: import.meta.env.VITE_PRIVACY_URL || '/privacy/personal',
}

function ensureAgreed(): boolean {
  if (!agreed.value) open.value = true
  return agreed.value
}

async function accept(): Promise<void> {
  if (!open.value) return
  open.value = false
  agreed.value = true
  await nextTick()
  emit('confirm')
}

defineExpose({ ensureAgreed })
</script>

<template>
  <div class="agreement">
    <input :id="checkboxId" v-model="agreed" type="checkbox" />
    <label :for="checkboxId">{{ t('ui.auth.login.agree') }}</label>
    <a :href="urls.terms" target="_blank" rel="noopener noreferrer">{{
      t('ui.auth.login.terms')
    }}</a>
    <span>{{ t('ui.auth.login.and') }}</span>
    <a :href="urls.privacy" target="_blank" rel="noopener noreferrer">{{
      t('ui.auth.login.privacy')
    }}</a>
  </div>
  <el-dialog
    v-model="open"
    append-to-body
    align-center
    width="min(416px, calc(100vw - 32px))"
    class="consent-dialog"
    :show-close="false"
    :title="t('ui.auth.login.consent_title')"
  >
    <template #header="{ titleId }">
      <div :id="titleId" class="consent-title">
        <el-icon color="#ffa710" :size="24"><warning-filled /></el-icon>
        {{ t('ui.auth.login.consent_title') }}
      </div>
    </template>
    <div class="consent-copy">
      {{ t('ui.auth.login.consent_prompt') }}
      <a :href="urls.terms" target="_blank" rel="noopener noreferrer">{{
        t('ui.auth.login.terms')
      }}</a>
      {{ t('ui.auth.login.and') }}
      <a :href="urls.privacy" target="_blank" rel="noopener noreferrer">{{
        t('ui.auth.login.privacy')
      }}</a>
    </div>
    <template #footer>
      <el-button @click="open = false">{{ t('ui.auth.login.decline') }}</el-button>
      <el-button type="primary" @click="accept">{{ t('ui.auth.login.accept') }}</el-button>
    </template>
  </el-dialog>
</template>

<style scoped>
@reference './theme.css';

:global(.el-dialog.consent-dialog) {
  @apply tw:rounded-[8px] tw:p-[20px_24px];
}
:global(.consent-dialog .el-dialog__header) {
  @apply tw:p-[0_0_6px];
}
.consent-title {
  @apply tw:flex tw:items-center tw:gap-[10px] tw:text-[16px] tw:font-semibold tw:text-heading;
}
.consent-copy {
  @apply tw:pl-[34px] tw:text-[14px] tw:leading-[27px] tw:text-heading;
}
.consent-copy a,
.agreement a {
  @apply tw:cursor-pointer tw:text-primary tw:[font:inherit] tw:[border:0] tw:p-0 tw:[background:none] tw:no-underline;
}
.agreement {
  @apply tw:flex tw:flex-wrap tw:items-center tw:gap-[7px] tw:text-[14px] tw:m-[27px_0_16px] tw:leading-[18px];
}
.agreement input {
  @apply tw:cursor-pointer tw:[accent-color:var(--el-color-primary)] tw:m-[0_2px_0_0] tw:w-[16px] tw:h-[16px];
}
.agreement input:not(:checked) {
  @apply tw:appearance-none tw:[border:1px_solid_#d9d9d9];
}

@media (max-width: 1000px) {
  .agreement {
    @apply tw:gap-[4px];
  }
}
@media (max-height: 540px) {
  .agreement {
    @apply tw:m-[20px_0_10px];
  }
}
</style>
