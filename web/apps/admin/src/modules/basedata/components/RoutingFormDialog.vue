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

import { ROUTING_OBJECT } from '../pages/routing-api'

/** 乐观并发冲突（BE-014）：别人已改过这条记录 */
const CONCURRENCY_CONFLICT = 'common.concurrency.conflict'

/**
 * 工艺路线新增 / 编辑 / 查看对话框（FE-209）：表头 + 适用物料 + 工序行由表单 Schema 渲染（SfForm 的明细子表），整单提交。
 * 标准工时是服务端用公式引擎求值的只读列，保存后随返回值显示；后端 400 的字段级错误（含同物料已有生效路线）回填到表单。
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
const readonly = computed(() => props.mode === 'view')
const title = computed(() => t(`ui.basedata.routing.dialog.${props.mode}`))

/** 只采用最后一次加载的结果（连续打开不同记录时旧响应可能后到） */
let sequence = 0

async function load(): Promise<void> {
  const current = ++sequence
  const id = props.recordId
  schema.value = null
  record.value = null
  loading.value = true
  try {
    const [formSchema, data] = await Promise.all([
      fetchFormSchema(api, ROUTING_OBJECT, props.mode),
      id === null ? null : api.basedata.getRouting(id),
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
  const request = toSaveRequest(schema.value, values.value, record.value?.version)
  saving.value = true
  try {
    const saved = await (props.recordId === null
      ? api.basedata.createRouting(request)
      : api.basedata.updateRouting(props.recordId, request))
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
  if (!error.errors || error.errors.length === 0) {
    notifyError(error, t)
  }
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
  <el-dialog v-model="open" :title="title" width="1100px" top="6vh" destroy-on-close>
    <div v-loading="loading" class="routing-form">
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
        :object-code="ROUTING_OBJECT"
        :state="String(record.values.status ?? '')"
        :load="() => api.basedata.getRoutingActions(record!.id)"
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
.routing-form {
  min-height: 160px;
}
</style>
