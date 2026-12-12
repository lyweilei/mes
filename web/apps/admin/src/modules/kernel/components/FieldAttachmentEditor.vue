<script setup lang="ts">
import { computed } from 'vue'
import { useI18n } from 'vue-i18n'

import {
  MAX_ACCEPT_COUNT,
  MAX_ATTACHMENT_COUNT,
  MAX_ATTACHMENT_SIZE_MB,
  type FieldDraft,
} from './field-draft'

/**
 * 附件字段的配置（BE-110 收尾，ADR 0034 #7–12）：最多文件数、单文件大小、允许的扩展名。
 * 只能在附件对象的配置内收窄，留空沿用对象配置。错误按后端路径 `attachment.*` 显示。
 */
defineProps<{ errors: ReadonlyMap<string, string> }>()
const draft = defineModel<FieldDraft>({ required: true })

const { t } = useI18n()

/** 扩展名错误可能落在整体（`attachment.accept`）或某一项（`attachment.accept[2]`） */
function acceptErrorOf(errors: ReadonlyMap<string, string>): string | undefined {
  const whole = errors.get('attachment.accept')
  if (whole) {
    return whole
  }
  const item = [...errors.keys()].find((key) => key.startsWith('attachment.accept['))
  return item ? errors.get(item) : undefined
}
const hint = computed(() =>
  t('ui.kernel.field_manage.form.attachment_hint', { max: MAX_ACCEPT_COUNT }),
)
</script>

<template>
  <el-divider content-position="left">
    {{ t('ui.kernel.field_manage.form.attachment') }}
  </el-divider>
  <el-form-item
    :label="t('ui.kernel.field_manage.form.attachment_max_count')"
    :error="errors.get('attachment.maxCount')"
  >
    <el-input-number
      v-model="draft.attachmentMaxCount"
      :min="1"
      :max="MAX_ATTACHMENT_COUNT"
      :value-on-clear="null"
    />
  </el-form-item>
  <el-form-item
    :label="t('ui.kernel.field_manage.form.attachment_max_size')"
    :error="errors.get('attachment.maxSizeMb')"
  >
    <el-input-number
      v-model="draft.attachmentMaxSizeMb"
      :min="1"
      :max="MAX_ATTACHMENT_SIZE_MB"
      :value-on-clear="null"
    />
  </el-form-item>
  <el-form-item
    :label="t('ui.kernel.field_manage.form.attachment_accept')"
    :error="acceptErrorOf(errors)"
  >
    <el-input v-model="draft.attachmentAccept" placeholder=".pdf, .png, .jpg" />
    <div class="field-attachment__hint">{{ hint }}</div>
  </el-form-item>
</template>

<style scoped>
.field-attachment__hint {
  width: 100%;
  font-size: var(--el-font-size-extra-small);
  line-height: 1.5;
  color: var(--el-text-color-secondary);
}
</style>
