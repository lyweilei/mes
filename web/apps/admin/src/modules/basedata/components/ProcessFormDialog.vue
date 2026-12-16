<script setup lang="ts">
import { isProblemDetails } from '@mes/api-client'
import {
  createFormValues,
  toSaveRequest,
  type FieldError,
  type FormSchema,
  type JsonValue,
  type RecordData,
} from '@mes/shared'
import { ElMessage, ElMessageBox } from 'element-plus'
import { computed, ref, shallowRef, useTemplateRef, watch } from 'vue'
import { useI18n } from 'vue-i18n'

import { useApi } from '@/platform/api/api-clients'
import { errorText, notifyError } from '@/platform/api/errors'
import { fetchFormSchema } from '@/platform/api/schemas'
import SfForm from '@/platform/schema-form/SfForm.vue'

import { PROCESS_OBJECT } from '../pages/process-api'

/** 乐观并发冲突（BE-014）：别人已改过这条记录 */
const CONCURRENCY_CONFLICT = 'common.concurrency.conflict'

/**
 * 工序新增 / 编辑（FE-208，F-B04）：整张表单由 Schema 渲染；「报工用户」「不良品项」是选择器子表（契约 1.2，ADR 0064），
 * 由 SfForm 直接渲染。报工用户没有行即「所有用户」（ADR 0062 #3）。
 */
const props = defineProps<{
  /** 编辑的记录 ID；`null` 为新增 */
  recordId: string | null
}>()
const open = defineModel<boolean>('open', { required: true })
const emit = defineEmits<{ saved: [record: RecordData] }>()

const { t } = useI18n()
const api = useApi()
const form = useTemplateRef<InstanceType<typeof SfForm>>('form')

const schema = shallowRef<FormSchema | null>(null)
const record = shallowRef<RecordData | null>(null)
const values = ref<Record<string, JsonValue>>({})
const loading = ref(false)
const saving = ref(false)
const title = computed(() =>
  t(
    props.recordId === null
      ? 'ui.basedata.process.dialog.create'
      : 'ui.basedata.process.dialog.edit',
  ),
)
/** 只采用最后一次加载的结果（连续打开不同记录时旧响应可能后到） */
let sequence = 0

async function load(): Promise<void> {
  const current = ++sequence
  const id = props.recordId
  schema.value = null
  loading.value = true
  try {
    const [formSchema, data] = await Promise.all([
      fetchFormSchema(api, PROCESS_OBJECT, id === null ? 'create' : 'edit'),
      id === null ? null : api.basedata.getProcess(id),
    ])
    if (current !== sequence) {
      return
    }
    record.value = data
    values.value = createFormValues(formSchema, data ?? undefined)
    schema.value = formSchema
  } catch (error) {
    if (current === sequence) {
      notifyError(error, t)
      open.value = false
    }
  } finally {
    if (current === sequence) {
      loading.value = false
    }
  }
}

async function save(): Promise<void> {
  if (schema.value === null || form.value?.validate() !== true) {
    return
  }
  const request = toSaveRequest(schema.value, values.value, record.value?.version)
  saving.value = true
  try {
    const saved = await (props.recordId === null
      ? api.basedata.createProcess(request)
      : api.basedata.updateProcess(props.recordId, request))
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
    form.value?.setErrors(error.errors as FieldError[])
  }
  if (isProblemDetails(error) && error.code === CONCURRENCY_CONFLICT) {
    const reload = await ElMessageBox.confirm(errorText(error, t), {
      type: 'warning',
      confirmButtonText: t('common.action.reload'),
      cancelButtonText: t('common.action.cancel'),
    }).then(
      () => true,
      () => false,
    )
    if (reload) {
      await load()
    }
    return
  }
  notifyError(error, t)
}

watch(
  open,
  (value) => {
    if (value) {
      void load()
    }
  },
  { immediate: true },
)
</script>

<template>
  <el-dialog v-model="open" :title="title" width="720px" destroy-on-close>
    <div v-loading="loading" class="process-form">
      <SfForm
        v-if="schema"
        ref="form"
        v-model="values"
        :schema="schema"
        :display="record?.display"
        :original="record?.values"
        :detail-display="record?.detailDisplay"
        :detail-attrs="record?.detailAttrs"
      />
    </div>
    <template #footer>
      <el-button @click="open = false">{{ t('common.action.cancel') }}</el-button>
      <el-button type="primary" :loading="saving" :disabled="!schema" @click="save">
        {{ t('common.action.save') }}
      </el-button>
    </template>
  </el-dialog>
</template>

<style scoped>
.process-form {
  min-height: 120px;
}
</style>
