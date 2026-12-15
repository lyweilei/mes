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

import {
  DEFECT_ITEMS,
  PROCESS_OBJECT,
  REPORT_USERS,
  defectItemLookup,
  rebuildRows,
  reportUserLookup,
  selectedTargets,
  type DetailKind,
} from '../pages/process-api'
import { referenceLookup } from '../pages/reference-lookup'
import DetailMultiPick from './DetailMultiPick.vue'

/** 乐观并发冲突（BE-014）：别人已改过这条记录 */
const CONCURRENCY_CONFLICT = 'common.concurrency.conflict'

/**
 * 工序新增 / 编辑（FE-208，F-B04）：表头由表单 Schema 渲染；「报工权限」「不良品项」是后端的两个明细子表，
 * 这里渲染成多选（ADR 0062 #2），保存时转回子表行。报工权限没有行即「所有用户」，不另设开关字段（ADR 0062 #3）。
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
const lookup = referenceLookup(api)
const userLookup = reportUserLookup(api)
const defectLookup = defectItemLookup(api)

const schema = shallowRef<FormSchema | null>(null)
const record = shallowRef<RecordData | null>(null)
const values = ref<Record<string, JsonValue>>({})
const scope = ref<'all' | 'specified'>('all')
const userIds = ref<string[]>([])
const defectIds = ref<string[]>([])
const detailErrors = ref<FieldError[]>([])
const loading = ref(false)
const saving = ref(false)
const title = computed(() =>
  t(
    props.recordId === null
      ? 'ui.basedata.process.dialog.create'
      : 'ui.basedata.process.dialog.edit',
  ),
)
/** 表头 Schema：子表由多选接管，不交给 SfForm 渲染 */
const headerSchema = computed(() => (schema.value ? { ...schema.value, details: [] } : null))

/** 回显：已选目标的文本与「已停用」标记（detailDisplay / detailAttrs 按行 id 索引） */
function rowInfo(kind: DetailKind) {
  const labels: Record<string, string> = {}
  const disabled = new Set<string>()
  const rows = record.value?.values[kind.key]
  for (const row of Array.isArray(rows) ? (rows as Record<string, JsonValue>[]) : []) {
    const target = row[kind.column]
    const rowId = row.id
    if (typeof target !== 'string' || typeof rowId !== 'string') {
      continue
    }
    const text = record.value?.detailDisplay?.[kind.key]?.[rowId]?.[kind.column]
    if (typeof text === 'string') {
      labels[target] = text
    }
    if (record.value?.detailAttrs?.[kind.key]?.[rowId]?.[kind.column]?.isEnabled === false) {
      disabled.add(target)
    }
  }
  return { labels, disabled }
}
/**
 * 子表目标列的字段权限（契约 §4.4）：
 * - 被隐藏：已有行只剩 id，没法知道选了谁——不显示控件，保存也不提交该子表（服务端视为未修改），否则会被当成全部取消而删光；
 * - 只读（或整个子表只读）：显示已选项但不可改，保存同样不提交（服务端会拒绝只读列上的新增）。
 */
function access(kind: DetailKind): { visible: boolean; locked: boolean } {
  const detail = schema.value?.details?.find((item) => item.key === kind.key)
  const column = detail?.fields.find((item) => item.key === kind.column)
  return {
    visible: column !== undefined && column.hidden !== true,
    locked: detail?.readonly === true || column?.readonly === true,
  }
}
const usersAccess = computed(() => access(REPORT_USERS))
const defectsAccess = computed(() => access(DEFECT_ITEMS))
const submittable = (kind: DetailKind): boolean => {
  const { visible, locked } = access(kind)
  return visible && !locked
}
const userInfo = computed(() => rowInfo(REPORT_USERS))
const defectInfo = computed(() => rowInfo(DEFECT_ITEMS))

const errorOf = (kind: DetailKind): string | undefined => {
  const found = detailErrors.value.find((e) => e.field.startsWith(kind.key))
  return found ? t(found.messageKey, (found.args ?? {}) as Record<string, JsonValue>) : undefined
}

/** 只采用最后一次加载的结果（连续打开不同记录时旧响应可能后到） */
let sequence = 0

async function load(): Promise<void> {
  const current = ++sequence
  const id = props.recordId
  schema.value = null
  detailErrors.value = []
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
    userIds.value = selectedTargets(values.value[REPORT_USERS.key], REPORT_USERS)
    defectIds.value = selectedTargets(values.value[DEFECT_ITEMS.key], DEFECT_ITEMS)
    scope.value = userIds.value.length > 0 ? 'specified' : 'all'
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
  detailErrors.value = []
  if (submittable(REPORT_USERS) && scope.value === 'specified' && userIds.value.length === 0) {
    detailErrors.value = [
      { field: REPORT_USERS.key, code: 'validation.required', messageKey: 'validation.required' },
    ]
    return
  }
  const original = record.value?.values ?? {}
  const submit: Record<string, JsonValue> = {
    ...values.value,
    [REPORT_USERS.key]: rebuildRows(
      scope.value === 'all' ? [] : userIds.value,
      original[REPORT_USERS.key],
      REPORT_USERS,
    ),
    [DEFECT_ITEMS.key]: rebuildRows(defectIds.value, original[DEFECT_ITEMS.key], DEFECT_ITEMS),
  }
  const request = toSaveRequest(schema.value, submit, record.value?.version)
  if (!submittable(REPORT_USERS)) {
    delete request.values[REPORT_USERS.key]
  }
  if (!submittable(DEFECT_ITEMS)) {
    delete request.values[DEFECT_ITEMS.key]
  }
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
    const list = error.errors as FieldError[]
    detailErrors.value = list.filter(
      (e) => e.field.startsWith(REPORT_USERS.key) || e.field.startsWith(DEFECT_ITEMS.key),
    )
    form.value?.setErrors(list)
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
      <template v-if="headerSchema">
        <SfForm
          ref="form"
          v-model="values"
          :schema="headerSchema"
          :display="record?.display"
          :original="record?.values"
          :lookup="lookup"
        />
        <el-form
          label-position="right"
          label-width="120px"
          class="process-form__details"
          @submit.prevent
        >
          <el-form-item
            v-if="usersAccess.visible"
            :label="t('ui.basedata.process.tab.report_users')"
            :error="errorOf(REPORT_USERS)"
          >
            <el-radio-group
              v-model="scope"
              class="process-form__scope"
              :disabled="usersAccess.locked"
            >
              <el-radio value="all">{{ t('ui.basedata.process.report_users_all') }}</el-radio>
              <el-radio value="specified">{{
                t('ui.basedata.process.report_users_specified')
              }}</el-radio>
            </el-radio-group>
            <DetailMultiPick
              v-if="scope === 'specified'"
              v-model="userIds"
              :disabled="usersAccess.locked"
              class="process-form__pick"
              :lookup="userLookup"
              :labels="userInfo.labels"
              :disabled-ids="userInfo.disabled"
            />
          </el-form-item>
          <el-form-item
            v-if="defectsAccess.visible"
            :label="t('ui.basedata.process.tab.defect_items')"
            :error="errorOf(DEFECT_ITEMS)"
          >
            <DetailMultiPick
              v-model="defectIds"
              :disabled="defectsAccess.locked"
              :lookup="defectLookup"
              :labels="defectInfo.labels"
              :disabled-ids="defectInfo.disabled"
            />
          </el-form-item>
        </el-form>
      </template>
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

.process-form__details {
  margin-top: var(--el-component-size-small, 12px);
}

.process-form__scope {
  display: flex;
  width: 100%;
}

.process-form__pick {
  width: 100%;
  margin-top: var(--el-spacing-sm, 8px);
}
</style>
