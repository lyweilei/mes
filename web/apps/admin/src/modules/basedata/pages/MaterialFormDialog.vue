<script setup lang="ts">
import { isProblemDetails } from '@mes/api-client'
import {
  Box,
  Calendar,
  Connection,
  Document,
  List,
  Paperclip,
  ScaleToOriginal,
  Tickets,
} from '@element-plus/icons-vue'
import {
  createFormValues,
  toSaveRequest,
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

import { MATERIAL_OBJECT } from './material-api'

/** 乐观并发冲突（BE-014）：别人已改过这条记录 */
const CONCURRENCY_CONFLICT = 'common.concurrency.conflict'

/**
 * 物料创建 / 编辑抽屉：表单 Schema（BE-009）+ 记录（BE-012）渲染 SfForm，保存走 create / update；
 * 后端 400 的字段级错误回填到表单，409 冲突时提示并可重新加载最新数据。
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
  t(props.recordId === null ? 'ui.basedata.material.create' : 'ui.basedata.material.dialog.edit'),
)

function fieldIcon(field: FormSchema['fields'][number]) {
  if (field.key === 'materialType') return Box
  if (field.key === 'uomId') return ScaleToOriginal
  if (field.key === 'code') return Tickets
  switch (field.type) {
    case 'reference':
    case 'multiReference':
      return Connection
    case 'select':
    case 'multiSelect':
      return List
    case 'attachment':
    case 'image':
      return Paperclip
    case 'datetime':
    case 'date':
      return Calendar
    default:
      return Document
  }
}

/** 只采用最后一次加载的结果（连续打开不同记录时旧响应可能后到） */
let sequence = 0

async function load(): Promise<void> {
  const current = ++sequence
  const id = props.recordId
  schema.value = null
  loading.value = true
  try {
    const [formSchema, data] = await Promise.all([
      fetchFormSchema(api, MATERIAL_OBJECT, id === null ? 'create' : 'edit'),
      id === null ? null : api.basedata.getMaterial(id),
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
      ? api.basedata.createMaterial(request)
      : api.basedata.updateMaterial(props.recordId, request))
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
    form.value?.setErrors(error.errors)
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
  <el-drawer
    v-model="open"
    :title="title"
    direction="rtl"
    size="min(100vw, max(80vw, 720px))"
    class="material-editor"
    append-to-body
    destroy-on-close
    :close-on-click-modal="false"
    :close-on-press-escape="!saving"
    :show-close="!saving"
  >
    <div v-loading="loading" class="material-form tw:min-h-[120px]">
      <SfForm
        v-if="schema"
        ref="form"
        v-model="values"
        single-column
        :schema="schema"
        :display="record?.display"
        :original="record?.values"
      >
        <template #fieldIcon="{ field }">
          <el-icon aria-hidden="true"><component :is="fieldIcon(field)" /></el-icon>
        </template>
      </SfForm>
    </div>
    <template #footer>
      <el-button :disabled="saving" @click="open = false">{{
        t('common.action.cancel')
      }}</el-button>
      <el-button type="primary" :loading="saving" :disabled="!schema" @click="save">
        {{ t('common.action.save') }}
      </el-button>
    </template>
  </el-drawer>
</template>

<style>
.material-editor.el-drawer {
  --el-drawer-padding-primary: var(--mes-space-6);
}
.material-editor .el-drawer__header {
  box-sizing: border-box;
  min-height: 50px;
  padding: 0 var(--mes-space-6);
  margin: 0;
  border-bottom: 1px solid var(--el-border-color-lighter);
  color: var(--el-text-color-primary);
}
.material-editor .el-drawer__title {
  font-size: var(--el-font-size-medium);
  font-weight: 600;
}
.material-editor .el-drawer__body {
  padding: var(--mes-space-5) var(--mes-space-6);
  overflow: auto;
}
.material-editor .material-form {
  max-width: 654px;
}
.material-editor .sf-field {
  margin-bottom: var(--mes-space-6);
}
.material-editor .sf-field .el-form-item__label {
  position: relative;
  align-items: center;
  height: auto;
  align-self: flex-start;
  min-height: var(--el-component-size);
  line-height: 1.25;
  color: var(--el-text-color-primary);
}
.material-editor .sf-field .el-form-item__label::before {
  position: absolute;
  right: 100%;
}
.material-editor .el-form-item__label .el-icon {
  flex: none;
  margin-right: var(--mes-space-1);
  font-size: var(--el-font-size-medium);
}
.material-editor .el-drawer__footer {
  display: flex;
  justify-content: flex-end;
  gap: var(--mes-space-4);
  padding: var(--mes-space-4) var(--mes-space-6);
  border-top: 1px solid var(--el-border-color-lighter);
}
.material-editor .el-drawer__footer .el-button {
  min-width: 80px;
  margin: 0;
}
@media (max-width: 520px) {
  .material-editor .material-form {
    --sf-label-width: 100px;
  }
}
</style>
