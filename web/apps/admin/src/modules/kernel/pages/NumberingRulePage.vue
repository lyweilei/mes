<script setup lang="ts">
// 编码规则配置（FE-105，F-K04）：选对象 → 编辑编码方式与分段 → 预览下一个编码 → 保存。
// 规则只影响之后新建的单据；预览不占号（ADR 0029 #9）。
import { isProblemDetails, type NumberingObjectDto, type SegmentDto } from '@mes/api-client'
import type { FieldError, JsonValue } from '@mes/shared'
import { ElMessage, ElMessageBox } from 'element-plus'
import { computed, ref, shallowRef } from 'vue'
import { useI18n } from 'vue-i18n'

import { useApi } from '@/platform/api/api-clients'
import { errorText, notifyError } from '@/platform/api/errors'

import NumberingSegmentsEditor from '../components/NumberingSegmentsEditor.vue'
import {
  NUMBERING_MODES,
  emptySegment,
  toSaveRequest,
  validateSegments,
} from '../components/numbering-draft'

const CONCURRENCY_CONFLICT = 'common.concurrency.conflict'

const { t, te } = useI18n()
const api = useApi()

const objects = shallowRef<NumberingObjectDto[]>([])
const selectedCode = ref<string | null>(null)
const mode = ref('manual')
const segments = ref<SegmentDto[]>([])
const version = ref<number | null>(null)
const errorList = ref<FieldError[]>([])
const loading = ref(false)
const failed = ref(false)
const saving = ref(false)
const previewing = ref(false)
const previewCode = ref<string | null>(null)
const categoryValues = ref<Record<string, string>>({})

const selected = computed(() => objects.value.find((o) => o.objectCode === selectedCode.value))
const categoryKeys = computed(() => selected.value?.categoryKeys ?? [])
/** 草稿里用到的分类段：预览要为它们给出取值 */
const usedCategories = computed(() => [
  ...new Set(
    segments.value.flatMap((s) => (s.kind === 'category' && s.categoryKey ? [s.categoryKey] : [])),
  ),
])
const errors = computed(() => {
  const map = new Map<string, string>()
  for (const item of errorList.value) {
    if (!map.has(item.field)) {
      map.set(item.field, t(item.messageKey, (item.args ?? {}) as Record<string, JsonValue>))
    }
  }
  return map
})

const objectName = (o: NumberingObjectDto): string => (te(o.nameKey) ? t(o.nameKey) : o.objectCode)
const categoryName = (key: string): string => {
  const resource = `numbering.${selectedCode.value}.category.${key}`
  return te(resource) ? t(resource) : key
}

function select(o: NumberingObjectDto): void {
  selectedCode.value = o.objectCode
  mode.value = o.mode
  // 没有任何规则的对象（默认手工、无分段）给一个流水段作为起点
  segments.value =
    o.segments.length > 0 ? o.segments.map((s) => ({ ...s })) : [emptySegment('serial')]
  version.value = o.version ?? null
  errorList.value = []
  previewCode.value = null
  categoryValues.value = {}
}

async function load(keep: string | null = selectedCode.value): Promise<void> {
  loading.value = true
  failed.value = false
  try {
    objects.value = await api.kernel.listNumberingObjects()
    const target = objects.value.find((o) => o.objectCode === keep) ?? objects.value[0]
    if (target) {
      select(target)
    }
  } catch (error) {
    failed.value = true
    notifyError(error, t)
  } finally {
    loading.value = false
  }
}

async function preview(): Promise<void> {
  const code = selectedCode.value
  if (!code) {
    return
  }
  errorList.value = validateSegments(segments.value, categoryKeys.value)
  if (errorList.value.length > 0) {
    return
  }
  previewing.value = true
  try {
    const request = toSaveRequest(mode.value, segments.value, version.value)
    const result = await api.kernel.previewNumbering(code, {
      segments: request.segments,
      categories: Object.fromEntries(
        usedCategories.value.map((key) => [key, categoryValues.value[key] ?? '']),
      ),
    })
    previewCode.value = result.code
  } catch (error) {
    previewCode.value = null
    applyFieldErrors(error)
    notifyError(error, t)
  } finally {
    previewing.value = false
  }
}

function applyFieldErrors(error: unknown): void {
  if (isProblemDetails(error) && error.errors && error.errors.length > 0) {
    errorList.value = error.errors as FieldError[]
  }
}

async function save(): Promise<void> {
  const code = selectedCode.value
  if (!code) {
    return
  }
  errorList.value = validateSegments(segments.value, categoryKeys.value)
  if (errorList.value.length > 0) {
    return
  }
  saving.value = true
  try {
    const saved = await api.kernel.saveNumberingRule(
      code,
      toSaveRequest(mode.value, segments.value, version.value),
    )
    ElMessage.success(t('common.message.saved'))
    objects.value = objects.value.map((o) => (o.objectCode === code ? saved : o))
    select(saved)
  } catch (error) {
    await onSaveFailed(error, code)
  } finally {
    saving.value = false
  }
}

async function onSaveFailed(error: unknown, code: string): Promise<void> {
  applyFieldErrors(error)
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
      await load(code)
    }
    return
  }
  notifyError(error, t)
}

void load()
</script>

<template>
  <el-card :header="t('ui.kernel.numbering.title')">
    <el-result v-if="failed" icon="error" :title="t('ui.kernel.numbering.load_failed')">
      <template #extra>
        <el-button type="primary" @click="load()">{{ t('common.action.retry') }}</el-button>
      </template>
    </el-result>
    <el-empty
      v-else-if="!loading && objects.length === 0"
      :description="t('ui.kernel.numbering.empty')"
    />
    <div v-else v-loading="loading" class="numbering-page">
      <el-menu class="numbering-page__objects" :default-active="selectedCode ?? ''">
        <el-menu-item
          v-for="o in objects"
          :key="o.objectCode"
          :index="o.objectCode"
          @click="select(o)"
        >
          <span>{{ objectName(o) }}</span>
          <el-tag v-if="!o.isConfigured" size="small" type="info" class="numbering-page__tag">
            {{ t('ui.kernel.numbering.not_configured') }}
          </el-tag>
        </el-menu-item>
      </el-menu>
      <el-form v-if="selected" class="numbering-page__editor" label-position="top" @submit.prevent>
        <el-form-item :label="t('ui.kernel.numbering.mode')" :error="errors.get('mode')">
          <el-radio-group v-model="mode">
            <el-radio v-for="m in NUMBERING_MODES" :key="m" :value="m">
              {{ t(`enum.kernel.numbering_mode.${m}`) }}
            </el-radio>
          </el-radio-group>
        </el-form-item>
        <el-form-item :label="t('ui.kernel.numbering.segments')" :error="errors.get('segments')">
          <NumberingSegmentsEditor
            v-model="segments"
            :object-code="selected.objectCode"
            :category-keys="categoryKeys"
            :errors="errors"
          />
          <div class="numbering-page__hint">{{ t('ui.kernel.numbering.segments_hint') }}</div>
        </el-form-item>
        <el-form-item
          v-for="key in usedCategories"
          :key="key"
          :label="t('ui.kernel.numbering.preview_category', { name: categoryName(key) })"
        >
          <el-input v-model="categoryValues[key]" class="numbering-page__category" />
        </el-form-item>
        <el-form-item :label="t('ui.kernel.numbering.preview_next')">
          <div class="numbering-page__preview">
            <el-button :loading="previewing" @click="preview">
              {{ t('ui.kernel.numbering.preview') }}
            </el-button>
            <code v-if="previewCode !== null" class="numbering-page__code">{{ previewCode }}</code>
            <span class="numbering-page__hint">{{ t('ui.kernel.numbering.preview_hint') }}</span>
          </div>
        </el-form-item>
        <el-form-item>
          <el-button
            v-permission="'kernel.numbering.manage'"
            type="primary"
            :loading="saving"
            @click="save"
          >
            {{ t('common.action.save') }}
          </el-button>
        </el-form-item>
      </el-form>
    </div>
  </el-card>
</template>

<style scoped>
.numbering-page {
  display: flex;
  gap: var(--el-spacing-lg, 24px);
  min-height: 240px;
}

.numbering-page__objects {
  flex: none;
  width: 220px;
}

.numbering-page__editor {
  flex: 1;
  min-width: 0;
}

.numbering-page__tag {
  margin-left: var(--el-spacing-sm, 8px);
}

.numbering-page__hint {
  font-size: var(--el-font-size-small);
  color: var(--el-text-color-secondary);
}

.numbering-page__category {
  width: 240px;
}

.numbering-page__preview {
  display: flex;
  gap: var(--el-spacing-md, 12px);
  align-items: center;
}

.numbering-page__code {
  font-size: var(--el-font-size-large);
  font-weight: 600;
}
</style>
