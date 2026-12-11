<script setup lang="ts">
import type { SegmentDto } from '@mes/api-client'
import { computed } from 'vue'
import { useI18n } from 'vue-i18n'

import {
  DATE_FORMATS,
  MAX_PREFIX_LENGTH,
  MAX_SEGMENTS,
  MAX_SERIAL_LENGTH,
  RESET_PERIODS,
  SEGMENT_KINDS,
  emptySegment,
  moveSegment,
  type SegmentKind,
} from './numbering-draft'

/** 分段编辑：按顺序增删、上下移动、逐段编辑属性；`errors` 的键是后端同款路径（`segments[0].text`） */
const props = defineProps<{
  objectCode: string
  categoryKeys: readonly string[]
  errors: ReadonlyMap<string, string>
  disabled?: boolean
}>()
const segments = defineModel<SegmentDto[]>({ required: true })

const { t, te } = useI18n()

// 没有声明分类键的对象不能添加分类段
const addableKinds = computed(() =>
  SEGMENT_KINDS.filter((kind) => kind !== 'category' || props.categoryKeys.length > 0),
)

function categoryLabel(key: string): string {
  const resource = `numbering.${props.objectCode}.category.${key}`
  return te(resource) ? t(resource) : key
}

function add(kind: SegmentKind): void {
  segments.value = [...segments.value, emptySegment(kind, props.categoryKeys)]
}

function remove(index: number): void {
  segments.value = segments.value.filter((_, i) => i !== index)
}

function move(index: number, offset: -1 | 1): void {
  segments.value = moveSegment(segments.value, index, offset)
}

function update(index: number, patch: Partial<SegmentDto>): void {
  segments.value = segments.value.map((s, i) => (i === index ? { ...s, ...patch } : s))
}

const err = (index: number, key: string): string | undefined =>
  props.errors.get(`segments[${index}].${key}`)
</script>

<template>
  <div class="numbering-segments">
    <div v-for="(segment, index) in segments" :key="index" class="numbering-segments__row">
      <el-tag class="numbering-segments__kind" size="small">
        {{ t(`enum.kernel.numbering_segment.${segment.kind}`) }}
      </el-tag>
      <el-form-item
        v-if="segment.kind === 'prefix'"
        class="numbering-segments__field"
        :label="t('ui.kernel.numbering.segment.text')"
        :error="err(index, 'text')"
      >
        <el-input
          :model-value="segment.text ?? ''"
          :maxlength="MAX_PREFIX_LENGTH"
          :disabled="disabled"
          :placeholder="t('ui.kernel.numbering.segment.text_placeholder')"
          @update:model-value="update(index, { text: $event })"
        />
      </el-form-item>
      <el-form-item
        v-else-if="segment.kind === 'date'"
        class="numbering-segments__field"
        :label="t('ui.kernel.numbering.segment.date_format')"
        :error="err(index, 'dateFormat')"
      >
        <el-select
          :model-value="segment.dateFormat"
          :disabled="disabled"
          @update:model-value="update(index, { dateFormat: $event })"
        >
          <el-option
            v-for="format in DATE_FORMATS"
            :key="format"
            :value="format"
            :label="t(`enum.kernel.numbering_date_format.${format}`)"
          />
        </el-select>
      </el-form-item>
      <el-form-item
        v-else-if="segment.kind === 'category'"
        class="numbering-segments__field"
        :label="t('ui.kernel.numbering.segment.category_key')"
        :error="err(index, 'categoryKey')"
      >
        <el-select
          :model-value="segment.categoryKey"
          :disabled="disabled"
          @update:model-value="update(index, { categoryKey: $event })"
        >
          <el-option
            v-for="key in categoryKeys"
            :key="key"
            :value="key"
            :label="categoryLabel(key)"
          />
        </el-select>
      </el-form-item>
      <template v-else>
        <el-form-item
          class="numbering-segments__field"
          :label="t('ui.kernel.numbering.segment.length')"
          :error="err(index, 'length')"
        >
          <el-input-number
            :model-value="segment.length ?? null"
            :min="1"
            :max="MAX_SERIAL_LENGTH"
            :disabled="disabled"
            :value-on-clear="null"
            @update:model-value="update(index, { length: $event })"
          />
        </el-form-item>
        <el-form-item
          class="numbering-segments__field"
          :label="t('ui.kernel.numbering.segment.start')"
          :error="err(index, 'start')"
        >
          <el-input-number
            :model-value="segment.start ?? null"
            :min="0"
            :disabled="disabled"
            :value-on-clear="null"
            @update:model-value="update(index, { start: $event })"
          />
        </el-form-item>
        <el-form-item
          class="numbering-segments__field"
          :label="t('ui.kernel.numbering.segment.reset')"
          :error="err(index, 'reset')"
        >
          <el-select
            :model-value="segment.reset ?? 'never'"
            :disabled="disabled"
            @update:model-value="update(index, { reset: $event })"
          >
            <el-option
              v-for="period in RESET_PERIODS"
              :key="period"
              :value="period"
              :label="t(`enum.kernel.numbering_reset.${period}`)"
            />
          </el-select>
        </el-form-item>
      </template>
      <div v-if="!disabled" class="numbering-segments__actions">
        <el-button link :disabled="index === 0" @click="move(index, -1)">
          {{ t('ui.kernel.numbering.move_up') }}
        </el-button>
        <el-button link :disabled="index === segments.length - 1" @click="move(index, 1)">
          {{ t('ui.kernel.numbering.move_down') }}
        </el-button>
        <el-button link type="danger" @click="remove(index)">
          {{ t('common.action.delete') }}
        </el-button>
      </div>
    </div>
    <el-dropdown
      v-if="!disabled"
      :disabled="segments.length >= MAX_SEGMENTS"
      @command="add($event as SegmentKind)"
    >
      <el-button :disabled="segments.length >= MAX_SEGMENTS">
        {{ t('ui.kernel.numbering.add_segment') }}
      </el-button>
      <template #dropdown>
        <el-dropdown-menu>
          <el-dropdown-item v-for="kind in addableKinds" :key="kind" :command="kind">
            {{ t(`enum.kernel.numbering_segment.${kind}`) }}
          </el-dropdown-item>
        </el-dropdown-menu>
      </template>
    </el-dropdown>
  </div>
</template>

<style scoped>
.numbering-segments__row {
  display: flex;
  flex-wrap: wrap;
  gap: var(--el-spacing-sm, 8px);
  align-items: flex-start;
  padding: var(--el-spacing-sm, 8px) 0;
  border-bottom: 1px solid var(--el-border-color-lighter);
}

.numbering-segments__kind {
  margin-top: 6px;
}

.numbering-segments__field {
  margin-bottom: 0;
}

.numbering-segments__actions {
  margin-left: auto;
}
</style>
