<script setup lang="ts">
import {
  isProblemDetails,
  type MaterialCategoryDto,
  type SaveMaterialCategoryRequest,
} from '@mes/api-client'
import type { FieldError, JsonValue } from '@mes/shared'
import { ElMessage, ElMessageBox } from 'element-plus'
import { computed, ref, watch } from 'vue'
import { useI18n } from 'vue-i18n'

import { useApi } from '@/platform/api/api-clients'
import { errorText, notifyError } from '@/platform/api/errors'

import { buildCategoryTree, selfAndDescendantIds, type CategoryNode } from '../pages/category-tree'

const CONCURRENCY_CONFLICT = 'common.concurrency.conflict'
const MAX_CODE = 50
const MAX_NAME = 100
const MAX_SEGMENT = 30
const SEGMENT_PATTERN = /^[A-Za-z0-9\-_./]+$/
const NUMBERING_OBJECT = 'basedata.material_category'

/**
 * 物料分类新增 / 修改（F-B02，BE-114）：编码创建后不可改，并按编码规则手工输入 / 自动生成 / 自动可改；
 * 上级不能选自己与下级（后端同样拒绝）；分类段（`codeSegment`）供物料编码规则使用，空则用分类编码。
 * 分类是带类型的 DTO（ADR 0048 #1），手写对话框。
 */
const props = defineProps<{
  categories: readonly MaterialCategoryDto[]
  category: MaterialCategoryDto | null
  defaultParentId?: string | null
}>()
const open = defineModel<boolean>('open', { required: true })
const emit = defineEmits<{ saved: [] }>()

const { t } = useI18n()
const api = useApi()

interface Draft {
  code: string
  name: string
  parentId: string | null
  codeSegment: string
  version: number | null
}

const emptyDraft = (parentId: string | null = null): Draft => ({
  code: '',
  name: '',
  parentId,
  codeSegment: '',
  version: null,
})

const draft = ref<Draft>(emptyDraft())
const errorList = ref<FieldError[]>([])
const saving = ref(false)
const editingId = ref<string | null>(null)
/** 编码方式：`manual` / `auto` / `auto_editable`；没有查看编码规则权限时按手工处理，由后端判定 */
const mode = ref('manual')

const creating = computed(() => editingId.value === null)
const codeRequired = computed(() => creating.value && mode.value === 'manual')
const showCode = computed(() => !creating.value || mode.value !== 'auto')
const title = computed(() =>
  t(creating.value ? 'ui.basedata.category.dialog.create' : 'ui.basedata.category.dialog.edit'),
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

const parentTree = computed<CategoryNode[]>(() => {
  const excluded = editingId.value
    ? selfAndDescendantIds(props.categories, editingId.value)
    : new Set<string>()
  return buildCategoryTree(props.categories.filter((c) => !excluded.has(c.id)))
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
  const segment = draft.value.codeSegment.trim()
  if (creating.value && mode.value !== 'auto') {
    if (code === '' && codeRequired.value) list.push(error('code', 'validation.required'))
    else if ([...code].length > MAX_CODE) {
      list.push(error('code', 'validation.max_length', { max: MAX_CODE }))
    }
  }
  if (name === '') list.push(error('name', 'validation.required'))
  else if ([...name].length > MAX_NAME) {
    list.push(error('name', 'validation.max_length', { max: MAX_NAME }))
  }
  if (segment !== '') {
    if (segment.length > MAX_SEGMENT) {
      list.push(error('codeSegment', 'validation.max_length', { max: MAX_SEGMENT }))
    } else if (!SEGMENT_PATTERN.test(segment)) {
      list.push(error('codeSegment', 'validation.pattern'))
    }
  }
  return list
}

function toRequest(): SaveMaterialCategoryRequest {
  const d = draft.value
  const code = d.code.trim()
  return {
    ...(creating.value && code !== '' ? { code } : {}),
    name: d.name.trim(),
    parentId: d.parentId,
    codeSegment: d.codeSegment.trim() === '' ? null : d.codeSegment.trim(),
    version: d.version,
  }
}

async function loadMode(): Promise<void> {
  try {
    mode.value = (await api.kernel.getNumberingObject(NUMBERING_OBJECT)).mode
  } catch {
    mode.value = 'manual'
  }
}

function reset(category: MaterialCategoryDto | null): void {
  editingId.value = category?.id ?? null
  errorList.value = []
  draft.value = category
    ? {
        code: category.code,
        name: category.name,
        parentId: category.parentId ?? null,
        codeSegment: category.codeSegment ?? '',
        version: category.version,
      }
    : emptyDraft(props.defaultParentId ?? null)
  if (category === null) {
    void loadMode()
  }
}

async function save(): Promise<void> {
  errorList.value = validate()
  if (errorList.value.length > 0) {
    return
  }
  saving.value = true
  try {
    if (editingId.value === null) {
      await api.basedata.createMaterialCategory(toRequest())
    } else {
      await api.basedata.updateMaterialCategory(editingId.value, toRequest())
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
        reset(await api.basedata.getMaterialCategory(editingId.value))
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
    reset(props.category)
  }
})
</script>

<template>
  <el-dialog v-model="open" :title="title" width="520px" destroy-on-close>
    <el-form :model="draft" label-width="110px" @submit.prevent>
      <el-form-item
        v-if="showCode"
        :label="t('ui.basedata.category.form.code')"
        :error="errors.get('code')"
        :required="codeRequired"
      >
        <el-input
          v-model="draft.code"
          :disabled="!creating"
          :maxlength="MAX_CODE"
          :placeholder="
            creating && mode === 'auto_editable' ? t('ui.basedata.category.form.code_auto') : ''
          "
        />
      </el-form-item>
      <el-alert
        v-else
        type="info"
        :closable="false"
        :title="t('ui.basedata.category.form.code_generated')"
        class="category-form__alert"
      />
      <el-form-item
        :label="t('ui.basedata.category.form.name')"
        :error="errors.get('name')"
        required
      >
        <el-input v-model="draft.name" :maxlength="MAX_NAME" />
      </el-form-item>
      <el-form-item :label="t('ui.basedata.category.form.parent')" :error="errors.get('parentId')">
        <el-tree-select
          v-model="draft.parentId"
          :data="parentTree"
          node-key="id"
          :props="{ label: 'name', children: 'children' }"
          check-strictly
          clearable
          filterable
          default-expand-all
          :placeholder="t('ui.basedata.category.form.parent_placeholder')"
        />
      </el-form-item>
      <el-form-item
        :label="t('ui.basedata.category.form.code_segment')"
        :error="errors.get('codeSegment')"
      >
        <el-input v-model="draft.codeSegment" :maxlength="MAX_SEGMENT" />
        <div class="category-form__hint">
          {{ t('ui.basedata.category.form.code_segment_hint') }}
        </div>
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

<style scoped>
.category-form__alert {
  margin-bottom: var(--el-spacing-md, 12px);
}

.category-form__hint {
  width: 100%;
  font-size: var(--el-font-size-extra-small);
  line-height: 1.5;
  color: var(--el-text-color-secondary);
}
</style>
