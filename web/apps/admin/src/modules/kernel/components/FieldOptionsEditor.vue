<script setup lang="ts">
import { useI18n } from 'vue-i18n'

import type { OptionDraft } from './field-draft'

/**
 * 单选 / 多选字段的选项编辑（F-K01）。已保存的选项值不可改、不能删除，只能停用（ADR 0009 #7）；
 * 本次新加的选项可以删除。错误按路径 `options[i].value` / `options[i].label` 显示在对应输入框下。
 */
defineProps<{
  /** 路径 → 错误文案 */
  errors: ReadonlyMap<string, string>
}>()
const options = defineModel<OptionDraft[]>({ required: true })

const { t } = useI18n()

function add(): void {
  options.value.push({ value: '', label: '', disabled: false, saved: false })
}

function remove(index: number): void {
  options.value.splice(index, 1)
}
</script>

<template>
  <div class="field-options">
    <div
      v-for="(option, index) in options"
      :key="index"
      class="field-options__row tw:flex tw:gap-ui-sm tw:items-start tw:mb-ui-sm"
    >
      <el-form-item class="field-options__value" :error="errors.get(`options[${index}].value`)">
        <el-input
          v-model="option.value"
          :disabled="option.saved"
          :placeholder="t('ui.kernel.field_manage.form.option_value')"
        />
      </el-form-item>
      <el-form-item class="field-options__label" :error="errors.get(`options[${index}].label`)">
        <el-input
          v-model="option.label"
          :placeholder="t('ui.kernel.field_manage.form.option_label')"
        />
      </el-form-item>
      <el-checkbox v-model="option.disabled">
        {{ t('ui.kernel.field_manage.form.option_disabled') }}
      </el-checkbox>
      <el-button v-if="!option.saved" link type="danger" @click="remove(index)">
        {{ t('common.action.delete') }}
      </el-button>
    </div>
    <el-button class="field-options__add" @click="add">
      {{ t('ui.kernel.field_manage.form.option_add') }}
    </el-button>
  </div>
</template>

<style scoped>
@reference '../../../app/styles/index.css';

.field-options {
  @apply tw:w-full;
}

.field-options__row :deep(.el-checkbox),
.field-options__row :deep(.el-button) {
  @apply tw:h-[var(--el-component-size,_32px)];
}

.field-options__value {
  @apply tw:flex-2 tw:mb-0;
}

.field-options__label {
  @apply tw:flex-3 tw:mb-0;
}
</style>
