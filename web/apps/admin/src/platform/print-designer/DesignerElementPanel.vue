<script setup lang="ts">
// 选中组件的「通用配置」（FE-321）：位置与尺寸、层级、锁定、每页重复、位置跟随、删除；多选时只给对齐 / 分布与删除。
// 各组件自己的「组件配置」在 FE-322 补；这里只给文本 / 二维码一个内容输入，保证设计器可用。
import type { PrintElementV2, PrintFieldsDto } from '@mes/api-client'
import { computed } from 'vue'
import { useI18n } from 'vue-i18n'

import { followTargets, keyPart, type ZMove } from './layout-ops'
import PropDynamicTable from './PropDynamicTable.vue'
import PropImage from './PropImage.vue'
import PropShape from './PropShape.vue'
import PropStaticTable from './PropStaticTable.vue'
import PropText from './PropText.vue'

const props = defineProps<{
  element: PrintElementV2
  elements: readonly PrintElementV2[]
  fields: PrintFieldsDto
  multiImage: boolean
  errors: ReadonlyMap<string, string>
  path: string
}>()
const emit = defineEmits<{
  patch: [changes: Partial<PrintElementV2>]
  reorder: [move: ZMove]
  follow: [targetId: string | null]
  remove: []
}>()

const { t } = useI18n()

const isLine = computed(() => props.element.type === 'line')
const canFollow = computed(() => props.element.type === 'qrcode' || props.element.type === 'image')
const targets = computed(() => followTargets(props.elements, props.element.id))
const locked = computed(() => props.element.locked === true)

const error = (key: string): string | undefined => props.errors.get(`${props.path}.${key}`)
const targetName = (target: PrintElementV2): string =>
  `${t(`ui.kernel.print_designer.type.${keyPart(target.type)}`)} ${target.id}`

const numeric: Array<{ key: 'x' | 'y' | 'width' | 'height'; label: string }> = [
  { key: 'x', label: 'ui.kernel.print_designer.x' },
  { key: 'y', label: 'ui.kernel.print_designer.y' },
  { key: 'width', label: 'ui.kernel.print_designer.width' },
  { key: 'height', label: 'ui.kernel.print_designer.height' },
]
const moves: ZMove[] = ['up', 'down', 'bottom', 'top']
</script>

<template>
  <el-form label-position="top" size="small" class="ep" @submit.prevent>
    <div class="ep__title tw:font-bold tw:mb-ui-sm">
      {{ t(`ui.kernel.print_designer.type.${keyPart(element.type)}`) }}
    </div>

    <PropText
      v-if="element.type === 'text' || element.type === 'qrcode'"
      :element="element"
      :fields="fields"
      :errors="errors"
      :path="path"
      @patch="(changes) => emit('patch', changes)"
    />
    <PropShape
      v-else-if="element.type === 'line' || element.type === 'rect'"
      :element="element"
      :errors="errors"
      :path="path"
      @patch="(changes) => emit('patch', changes)"
    />
    <PropImage
      v-else-if="element.type === 'image'"
      :element="element"
      :fields="fields"
      :multi-image="multiImage"
      :errors="errors"
      :path="path"
      @patch="(changes) => emit('patch', changes)"
    />
    <PropStaticTable
      v-else-if="element.type === 'staticTable'"
      :element="element"
      :fields="fields"
      :errors="errors"
      :path="path"
      @patch="(changes) => emit('patch', changes)"
    />
    <PropDynamicTable
      v-else-if="element.type === 'dynamicTable'"
      :element="element"
      :fields="fields"
      :errors="errors"
      :path="path"
      @patch="(changes) => emit('patch', changes)"
    />

    <div class="ep__section tw:text-ui-xs tw:text-muted tw:mb-ui-xs tw:mt-ui-sm">
      {{ t('ui.kernel.print_designer.general') }}
    </div>
    <div v-if="!isLine" class="ep__grid">
      <el-form-item
        v-for="item in numeric"
        :key="item.key"
        :label="t(item.label)"
        :error="error(item.key)"
      >
        <el-input-number
          :model-value="element[item.key] ?? 0"
          :min="0"
          :max="1000"
          :step="1"
          :precision="1"
          :controls="false"
          :disabled="locked"
          :data-test="`prop-${item.key}`"
          @change="(v) => v !== undefined && emit('patch', { [item.key]: v })"
        />
      </el-form-item>
    </div>

    <el-form-item :label="t('ui.kernel.print_designer.layer')">
      <el-button-group>
        <el-button
          v-for="move in moves"
          :key="move"
          size="small"
          :data-test="`layer-${move}`"
          @click="emit('reorder', move)"
        >
          {{ t(`ui.kernel.print_designer.layer_${move}`) }}
        </el-button>
      </el-button-group>
    </el-form-item>

    <el-form-item v-if="canFollow" :label="t('ui.kernel.print_designer.follow')">
      <el-select
        :model-value="element.followId ?? ''"
        clearable
        :placeholder="t('ui.kernel.print_designer.follow_none')"
        data-test="follow"
        @change="(v: string) => emit('follow', v || null)"
      >
        <el-option
          v-for="target in targets"
          :key="target.id"
          :value="target.id"
          :label="targetName(target)"
        />
      </el-select>
      <div class="tw:text-ui-xs tw:text-muted tw:mt-ui-xs">
        {{ t('ui.kernel.print_designer.follow_hint') }}
      </div>
    </el-form-item>

    <el-form-item>
      <el-checkbox
        :model-value="locked"
        data-test="locked"
        @change="(v) => emit('patch', { locked: !!v })"
      >
        {{ t('ui.kernel.print_designer.lock') }}
      </el-checkbox>
      <el-checkbox
        :model-value="element.repeatEveryPage === true"
        data-test="repeat"
        @change="(v) => emit('patch', { repeatEveryPage: !!v })"
      >
        {{ t('ui.kernel.print_designer.repeat') }}
      </el-checkbox>
    </el-form-item>

    <el-button type="danger" plain size="small" data-test="remove" @click="emit('remove')">
      {{ t('common.action.delete') }}
    </el-button>
  </el-form>
</template>

<style scoped>
@reference '../../app/styles/index.css';

.ep__grid {
  @apply tw:grid tw:grid-cols-2 tw:gap-x-ui-sm;
}

.ep :deep(.el-input-number) {
  @apply tw:w-full;
}
</style>
