<script setup lang="ts">
import { useI18n } from 'vue-i18n'

const phone = defineModel<string>({ required: true })
const { t } = useI18n()
</script>

<template>
  <el-input
    v-model="phone"
    maxlength="11"
    inputmode="numeric"
    autocomplete="tel"
    :aria-label="t('ui.auth.login.phone')"
    :placeholder="t('ui.auth.login.phone_placeholder')"
  >
    <template #prefix>
      <svg
        class="tw:w-[20px] tw:fill-none tw:stroke-current tw:text-[#999]"
        viewBox="0 0 20 20"
        aria-hidden="true"
      >
        <path d="M3 1h14v18H3zM7 15h6" stroke-width="2" />
      </svg>
      <select aria-label="+86" class="dial">
        <option>{{ t('ui.auth.login.dial') }}</option>
      </select>
    </template>
  </el-input>
</template>

<style scoped>
@reference './theme.css';

.dial {
  @apply tw:ml-[8px] tw:mr-[15px]! tw:w-[64px] tw:[border:none] tw:bg-white tw:[font:inherit];
}
</style>
