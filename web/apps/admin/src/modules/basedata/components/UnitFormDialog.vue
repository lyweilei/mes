<script setup lang="ts">
import { isProblemDetails, type SaveUnitRequest, type UnitDto } from '@mes/api-client'
import type { FieldError, JsonValue } from '@mes/shared'
import { ElMessage, ElMessageBox } from 'element-plus'
import { computed, ref, watch } from 'vue'
import { useI18n } from 'vue-i18n'

import { useApi } from '@/platform/api/api-clients'
import { errorText, notifyError } from '@/platform/api/errors'

const CONCURRENCY_CONFLICT = 'common.concurrency.conflict'
const MAX_CODE = 20
const MAX_NAME = 50
const MAX_SCALE = 6
const ROUNDINGS = ['half_up', 'up', 'down'] as const

/**
 * 计量单位新增 / 修改（F-B01，BE-113）：编码创建后不可改；精度 0–6 位、取舍规则三选一。
 * 单位是带类型的 DTO 而非 Schema 记录（ADR 0048 #1），所以这里是手写对话框；后端字段级错误回填到输入框。
 */
const props = defineProps<{ unit: UnitDto | null }>()
const open = defineModel<boolean>('open', { required: true })
const emit = defineEmits<{ saved: [] }>()

const { t } = useI18n()
const api = useApi()

interface Draft {
  code: string
  name: string
  scale: number
  rounding: string
  isEnabled: boolean
  version: number | null
}

const emptyDraft = (): Draft => ({
  code: '',
  name: '',
  scale: 2,
  rounding: 'half_up',
  isEnabled: true,
  version: null,
})

const draft = ref<Draft>(emptyDraft())
const errorList = ref<FieldError[]>([])
const saving = ref(false)
const editingId = ref<string | null>(null)

const creating = computed(() => editingId.value === null)
const title = computed(() =>
  t(creating.value ? 'ui.basedata.unit.dialog.create' : 'ui.basedata.unit.dialog.edit'),
)
const errors = computed(() => {
  const map = new Map<string, string>()
  for (const item of errorList.value) {
    if (!map.has(item.field)) {
      map.set(item.field, t(item.messageKey, (item.args ?? {}) as Record<string, JsonValue>))
    }
  }
  return map
})

const error = (field: string, key: string, args?: Record<string, JsonValue>): FieldError => ({
  field,
  code: key,
  messageKey: key,
  ...(args ? { args } : {}),
})

function validate(): FieldError[] {
  const list: FieldError[] = []
  const code = draft.value.code.trim()
  const name = draft.value.name.trim()
  if (creating.value) {
    if (code === '') list.push(error('code', 'validation.required'))
    else if ([...code].length > MAX_CODE) {
      list.push(error('code', 'validation.max_length', { max: MAX_CODE }))
    }
  }
  if (name === '') list.push(error('name', 'validation.required'))
  else if ([...name].length > MAX_NAME) {
    list.push(error('name', 'validation.max_length', { max: MAX_NAME }))
  }
  return list
}

function toRequest(): SaveUnitRequest {
  const d = draft.value
  return {
    ...(creating.value ? { code: d.code.trim() } : {}),
    name: d.name.trim(),
    scale: d.scale,
    rounding: d.rounding,
    isEnabled: d.isEnabled,
    version: d.version,
  }
}

function reset(unit: UnitDto | null): void {
  editingId.value = unit?.id ?? null
  errorList.value = []
  draft.value = unit
    ? {
        code: unit.code,
        name: unit.name,
        scale: unit.scale,
        rounding: unit.rounding,
        isEnabled: unit.isEnabled,
        version: unit.version,
      }
    : emptyDraft()
}

async function save(): Promise<void> {
  errorList.value = validate()
  if (errorList.value.length > 0) {
    return
  }
  saving.value = true
  try {
    if (editingId.value === null) {
      await api.basedata.createUnit(toRequest())
    } else {
      await api.basedata.updateUnit(editingId.value, toRequest())
    }
    ElMessage.success(t('common.message.saved'))
    open.value = false
    emit('saved')
  } catch (e) {
    await onSaveFailed(e)
  } finally {
    saving.value = false
  }
}

async function onSaveFailed(e: unknown): Promise<void> {
  if (isProblemDetails(e) && e.errors && e.errors.length > 0) {
    errorList.value = e.errors as FieldError[]
  }
  if (isProblemDetails(e) && e.code === CONCURRENCY_CONFLICT && editingId.value) {
    const reload = await ElMessageBox.confirm(errorText(e, t), {
      type: 'warning',
      confirmButtonText: t('common.action.reload'),
      cancelButtonText: t('common.action.cancel'),
    }).then(
      () => true,
      () => false,
    )
    if (reload) {
      try {
        reset(await api.basedata.getUnit(editingId.value))
      } catch (reloadError) {
        notifyError(reloadError, t)
      }
    }
    return
  }
  notifyError(e, t)
}

watch(open, (value) => {
  if (value) {
    reset(props.unit)
  }
})
</script>

<template>
  <el-dialog v-model="open" :title="title" width="480px" destroy-on-close>
    <el-form :model="draft" label-width="100px" @submit.prevent>
      <el-form-item
        :label="t('ui.basedata.unit.form.code')"
        :error="errors.get('code')"
        :required="creating"
      >
        <el-input v-model="draft.code" :disabled="!creating" :maxlength="MAX_CODE" />
      </el-form-item>
      <el-form-item :label="t('ui.basedata.unit.form.name')" :error="errors.get('name')" required>
        <el-input v-model="draft.name" :maxlength="MAX_NAME" />
      </el-form-item>
      <el-form-item :label="t('ui.basedata.unit.form.scale')" :error="errors.get('scale')">
        <el-input-number v-model="draft.scale" :min="0" :max="MAX_SCALE" />
      </el-form-item>
      <el-form-item :label="t('ui.basedata.unit.form.rounding')" :error="errors.get('rounding')">
        <el-select v-model="draft.rounding">
          <el-option
            v-for="rule in ROUNDINGS"
            :key="rule"
            :value="rule"
            :label="t(`enum.kernel.rounding.${rule}`)"
          />
        </el-select>
      </el-form-item>
      <el-form-item :label="t('ui.basedata.unit.form.enabled')">
        <el-switch v-model="draft.isEnabled" />
      </el-form-item>
    </el-form>
    <template #footer>
      <el-button @click="open = false">{{ t('common.action.cancel') }}</el-button>
      <el-button type="primary" :loading="saving" @click="save">
        {{ t('common.action.save') }}
      </el-button>
    </template>
  </el-dialog>
</template>
