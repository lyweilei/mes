<script setup lang="ts">
import { isProblemDetails } from '@mes/api-client'
import {
  createFormValues,
  toSaveRequest,
  type FormMode,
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
import SfStatusActions from '@/platform/workflow/SfStatusActions.vue'

import { BOM_CIRCULAR_REFERENCE, BOM_OBJECT } from '../pages/bom-api'
import { circularPathOf } from '../pages/bom-tree'

/** 乐观并发冲突（BE-014）：别人已改过这条记录 */
const CONCURRENCY_CONFLICT = 'common.concurrency.conflict'

/**
 * BOM 新增 / 编辑 / 查看对话框（FE-210）：表头 + 明细子表由表单 Schema 渲染（SfForm 的明细子表），整单提交。
 * 后端 400 的字段级错误回填到表单；循环引用另在顶部提示完整物料链（F-B06）。
 */
const props = defineProps<{
  /** 记录 ID；新增时为 `null` */
  recordId: string | null
  mode: FormMode
}>()
const open = defineModel<boolean>('open', { required: true })
const emit = defineEmits<{
  saved: [record: RecordData]
  /** 详情里点了状态动作（FE-201）：弹窗先关闭，确认与调接口由列表页处理 */
  action: [action: string, record: RecordData]
}>()

const { t } = useI18n()
const api = useApi()
const form = useTemplateRef<InstanceType<typeof SfForm>>('form')

const schema = shallowRef<FormSchema | null>(null)
const record = shallowRef<RecordData | null>(null)
const values = ref<Record<string, JsonValue>>({})
const loading = ref(false)
const saving = ref(false)
const circularPath = ref<string | null>(null)
const readonly = computed(() => props.mode === 'view')
const title = computed(() => t(`ui.basedata.bom.dialog.${props.mode}`))

/** 只采用最后一次加载的结果（连续打开不同记录时旧响应可能后到） */
let sequence = 0

async function load(): Promise<void> {
  const current = ++sequence
  const id = props.recordId
  schema.value = null
  record.value = null
  circularPath.value = null
  loading.value = true
  try {
    const [formSchema, data] = await Promise.all([
      fetchFormSchema(api, BOM_OBJECT, props.mode),
      id === null ? null : api.basedata.getBom(id),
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

function runAction(action: string): void {
  if (record.value) {
    const current = record.value
    open.value = false
    emit('action', action, current)
  }
}

async function save(): Promise<void> {
  if (schema.value === null || form.value?.validate() !== true) {
    return
  }
  circularPath.value = null
  const request = toSaveRequest(schema.value, values.value, record.value?.version)
  saving.value = true
  try {
    const saved = await (props.recordId === null
      ? api.basedata.createBom(request)
      : api.basedata.updateBom(props.recordId, request))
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
  if (!isProblemDetails(error)) {
    notifyError(error, t)
    return
  }
  if (error.errors && error.errors.length > 0) {
    form.value?.setErrors(error.errors)
    circularPath.value = circularPathOf(error.errors, BOM_CIRCULAR_REFERENCE)
  }
  if (error.code === BOM_CIRCULAR_REFERENCE) {
    const path = error.args?.path
    circularPath.value = typeof path === 'string' ? path : circularPath.value
    return
  }
  if (error.code === CONCURRENCY_CONFLICT) {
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
  <el-dialog v-model="open" :title="title" width="960px" top="6vh" destroy-on-close>
    <div v-loading="loading" class="bom-form">
      <el-alert
        v-if="circularPath"
        type="error"
        show-icon
        :closable="false"
        :title="t('ui.basedata.bom.circular.title')"
        :description="t('error.basedata.bom.circular_reference', { path: circularPath })"
        class="bom-form__circular"
      />
      <SfForm
        v-if="schema"
        ref="form"
        v-model="values"
        :schema="schema"
        :display="record?.display"
        :original="record?.values"
        :detail-display="record?.detailDisplay"
        :attrs="record?.attrs"
        :detail-attrs="record?.detailAttrs"
      />
    </div>
    <template #footer>
      <SfStatusActions
        v-if="readonly && record"
        :object-code="BOM_OBJECT"
        :state="String(record.values.status ?? '')"
        :load="() => api.basedata.getBomActions(record!.id)"
        :handled="['submit', 'deactivate']"
        :dangerous="['deactivate']"
        button-type="default"
        @run="runAction"
      />
      <el-button @click="open = false">
        {{ t(readonly ? 'common.action.close' : 'common.action.cancel') }}
      </el-button>
      <el-button
        v-if="!readonly"
        type="primary"
        :loading="saving"
        :disabled="!schema"
        @click="save"
      >
        {{ t('common.action.save') }}
      </el-button>
    </template>
  </el-dialog>
</template>

<style scoped>
@reference '../../../app/styles/index.css';

.bom-form {
  @apply tw:min-h-[160px];
}

.bom-form__circular {
  @apply tw:mb-[var(--el-component-size-small,_12px)];
}
</style>
