<script setup lang="ts">
import { isProblemDetails, type FieldDefinitionDto, type FieldType } from '@mes/api-client'
import type { FieldError, JsonValue } from '@mes/shared'
import { ElMessage, ElMessageBox } from 'element-plus'
import { computed, ref, watch } from 'vue'
import { useI18n } from 'vue-i18n'

import { useApi } from '@/platform/api/api-clients'
import { errorText, notifyError } from '@/platform/api/errors'

import FieldAttachmentEditor from './FieldAttachmentEditor.vue'
import FieldOptionsEditor from './FieldOptionsEditor.vue'
import {
  CUSTOM_FIELD_TYPES,
  MAX_SCALE,
  MAX_TEXT_LENGTH,
  draftFromField,
  emptyDraft,
  hasAttachment,
  hasLength,
  hasOptions,
  hasPattern,
  hasRange,
  hasReference,
  toCreateRequest,
  toUpdateRequest,
  validateDraft,
  type FieldDraft,
} from './field-draft'
import { fieldTypeLabelKey } from './field-labels'
import { useReferenceTargets } from './useReferenceTargets'

/** 乐观并发冲突（BE-014）：别人已改过这个字段 */
const CONCURRENCY_CONFLICT = 'common.concurrency.conflict'

/**
 * 自定义字段的新增 / 修改对话框（F-K01、BE-008）。编码与类型创建后不可改；
 * 前端先按与后端一致的规则校验（`validateDraft`），后端 400 的字段级错误按同样的路径回填，
 * 409 冲突时提示并可重新加载最新定义。
 */
const props = defineProps<{
  objectCode: string
  /** 修改的字段；`null` 为新增 */
  field: FieldDefinitionDto | null
}>()
const open = defineModel<boolean>('open', { required: true })
const emit = defineEmits<{ saved: [field: FieldDefinitionDto] }>()

const { t } = useI18n()
const api = useApi()

const draft = ref<FieldDraft>(emptyDraft())
const errorList = ref<FieldError[]>([])
const saving = ref(false)
/** 当前编辑的字段键（冲突后重新加载时用） */
const editingKey = ref<string | null>(null)

const creating = computed(() => editingKey.value === null)
const title = computed(() =>
  t(creating.value ? 'ui.kernel.field_manage.dialog.create' : 'ui.kernel.field_manage.dialog.edit'),
)
/** 路径 → 文案；同一路径只显示第一条 */
const errors = computed(() => {
  const map = new Map<string, string>()
  for (const item of errorList.value) {
    if (!map.has(item.field)) {
      map.set(item.field, t(item.messageKey, (item.args ?? {}) as Record<string, JsonValue>))
    }
  }
  return map
})
const typeOptions = computed(() =>
  CUSTOM_FIELD_TYPES.map((type) => ({ value: type, label: t(fieldTypeLabelKey(type)) })),
)
const showOptions = computed(() => hasOptions(draft.value.type))
const showScale = computed(() => draft.value.type === 'decimal' || draft.value.type === 'money')
const showLength = computed(() => hasLength(draft.value.type))
const showRange = computed(() => hasRange(draft.value.type))
const showPattern = computed(() => hasPattern(draft.value.type))
const showReference = computed(() => hasReference(draft.value.type))
const showAttachment = computed(() => hasAttachment(draft.value.type))
const showRules = computed(() => showLength.value || showRange.value || showPattern.value)

const { targets, load: loadTargets, label: targetLabel } = useReferenceTargets()

function reset(field: FieldDefinitionDto | null): void {
  editingKey.value = field?.key ?? null
  draft.value = field ? draftFromField(field) : emptyDraft()
  errorList.value = []
  if (hasReference(draft.value.type)) {
    void loadTargets()
  }
}

function onTypeChange(type: FieldType): void {
  // 选择类型至少要有一个选项，切换过来时给一行空白选项
  if (hasReference(type)) {
    void loadTargets()
  }
  if (hasOptions(type) && draft.value.options.length === 0) {
    draft.value.options.push({ value: '', label: '', disabled: false, saved: false })
  }
}

async function save(): Promise<void> {
  errorList.value = validateDraft(draft.value, creating.value)
  if (errorList.value.length > 0) {
    return
  }
  saving.value = true
  try {
    const saved = await (editingKey.value === null
      ? api.kernel.createCustomField(props.objectCode, toCreateRequest(draft.value))
      : api.kernel.updateField(props.objectCode, editingKey.value, toUpdateRequest(draft.value)))
    ElMessage.success(t('common.message.saved'))
    open.value = false
    emit('saved', saved)
  } catch (error) {
    await onSaveFailed(error)
  } finally {
    saving.value = false
  }
}

async function onSaveFailed(error: unknown): Promise<void> {
  if (isProblemDetails(error) && error.errors && error.errors.length > 0) {
    errorList.value = error.errors as FieldError[]
  }
  if (isProblemDetails(error) && error.code === CONCURRENCY_CONFLICT && editingKey.value) {
    const reload = await ElMessageBox.confirm(errorText(error, t), {
      type: 'warning',
      confirmButtonText: t('common.action.reload'),
      cancelButtonText: t('common.action.cancel'),
    }).then(
      () => true,
      () => false,
    )
    if (reload) {
      await reloadField(editingKey.value)
    }
    return
  }
  notifyError(error, t)
}

async function reloadField(key: string): Promise<void> {
  try {
    reset(await api.kernel.getField(props.objectCode, key))
  } catch (error) {
    notifyError(error, t)
  }
}

watch(
  open,
  (value) => {
    if (value) {
      reset(props.field)
    }
  },
  { immediate: true },
)
</script>

<template>
  <el-dialog v-model="open" :title="title" width="720px" destroy-on-close>
    <el-form class="field-edit" label-width="120px" @submit.prevent>
      <el-form-item
        :label="t('ui.kernel.field_manage.form.code')"
        :error="errors.get('code')"
        required
      >
        <el-input v-model="draft.code" :disabled="!creating" maxlength="40" />
        <div class="field-edit__hint tw:w-full tw:text-ui-xs tw:leading-[1.5] tw:text-muted">
          {{ t('ui.kernel.field_manage.form.code_hint') }}
        </div>
      </el-form-item>
      <el-form-item
        :label="t('ui.kernel.field_manage.form.type')"
        :error="errors.get('type')"
        required
      >
        <el-select v-model="draft.type" :disabled="!creating" @change="onTypeChange">
          <el-option
            v-for="item in typeOptions"
            :key="item.value"
            :value="item.value"
            :label="item.label"
          />
        </el-select>
        <div class="field-edit__hint tw:w-full tw:text-ui-xs tw:leading-[1.5] tw:text-muted">
          {{ t('ui.kernel.field_manage.form.type_hint') }}
        </div>
      </el-form-item>
      <el-form-item
        :label="t('ui.kernel.field_manage.form.name')"
        :error="errors.get('name')"
        required
      >
        <el-input v-model="draft.name" />
      </el-form-item>
      <el-form-item :label="t('ui.kernel.field_manage.form.help')" :error="errors.get('help')">
        <el-input v-model="draft.help" />
      </el-form-item>
      <el-form-item :label="t('ui.kernel.field_manage.form.attributes')">
        <el-checkbox v-model="draft.required">{{
          t('ui.kernel.field_manage.form.required')
        }}</el-checkbox>
        <el-checkbox v-model="draft.filterable">
          {{ t('ui.kernel.field_manage.form.filterable') }}
        </el-checkbox>
        <el-checkbox v-model="draft.listVisible">
          {{ t('ui.kernel.field_manage.form.list_visible') }}
        </el-checkbox>
        <el-checkbox v-model="draft.exportable">
          {{ t('ui.kernel.field_manage.form.exportable') }}
        </el-checkbox>
        <div class="field-edit__hint tw:w-full tw:text-ui-xs tw:leading-[1.5] tw:text-muted">
          {{ t('ui.kernel.field_manage.form.filterable_hint') }}
        </div>
      </el-form-item>
      <el-form-item
        v-if="showReference"
        :label="t('ui.kernel.field_manage.form.reference_object')"
        :error="errors.get('referenceObject')"
        required
      >
        <el-select v-model="draft.referenceObject" :disabled="!creating">
          <el-option
            v-for="item in targets"
            :key="item.objectCode"
            :value="item.objectCode"
            :label="targetLabel(item.objectCode)"
          />
        </el-select>
        <div class="field-edit__hint tw:w-full tw:text-ui-xs tw:leading-[1.5] tw:text-muted">
          {{ t('ui.kernel.field_manage.form.reference_object_hint') }}
        </div>
      </el-form-item>
      <el-form-item
        v-if="showOptions"
        :label="t('ui.kernel.field_manage.form.options')"
        :error="errors.get('options')"
        required
      >
        <FieldOptionsEditor v-model="draft.options" :errors="errors" />
      </el-form-item>
      <el-form-item
        v-if="showScale"
        :label="t('ui.kernel.field_manage.form.scale')"
        :error="errors.get('scale')"
      >
        <el-input-number v-model="draft.scale" :min="0" :max="MAX_SCALE" :value-on-clear="null" />
      </el-form-item>
      <FieldAttachmentEditor v-if="showAttachment" v-model="draft" :errors="errors" />
      <el-divider v-if="showRules" content-position="left">
        {{ t('ui.kernel.field_manage.form.rules') }}
      </el-divider>
      <template v-if="showLength">
        <el-form-item
          :label="t('ui.kernel.field_manage.form.min_length')"
          :error="errors.get('rules.minLength')"
        >
          <el-input-number
            v-model="draft.minLength"
            :min="0"
            :max="MAX_TEXT_LENGTH"
            :value-on-clear="null"
          />
        </el-form-item>
        <el-form-item
          :label="t('ui.kernel.field_manage.form.max_length')"
          :error="errors.get('rules.maxLength')"
        >
          <el-input-number
            v-model="draft.maxLength"
            :min="0"
            :max="MAX_TEXT_LENGTH"
            :value-on-clear="null"
          />
        </el-form-item>
      </template>
      <template v-if="showRange">
        <el-form-item
          :label="t('ui.kernel.field_manage.form.min')"
          :error="errors.get('rules.min')"
        >
          <el-input v-model="draft.min" />
        </el-form-item>
        <el-form-item
          :label="t('ui.kernel.field_manage.form.max')"
          :error="errors.get('rules.max')"
        >
          <el-input v-model="draft.max" />
        </el-form-item>
      </template>
      <el-form-item
        v-if="showPattern"
        :label="t('ui.kernel.field_manage.form.pattern')"
        :error="errors.get('rules.pattern')"
      >
        <el-input v-model="draft.pattern" />
      </el-form-item>
      <el-alert
        v-if="errors.get('rules')"
        type="error"
        :closable="false"
        :title="errors.get('rules')"
      />
    </el-form>
    <template #footer>
      <el-button @click="open = false">{{ t('common.action.cancel') }}</el-button>
      <el-button type="primary" :loading="saving" @click="save">
        {{ t('common.action.save') }}
      </el-button>
    </template>
  </el-dialog>
</template>
