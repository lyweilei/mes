<script setup lang="ts">
// 打印模板设计器（FE-321，v2）：左侧组件库（只能拖入画布）、中间工具栏 + 画布、右侧属性（未选中时是模板配置）。
// 版面是 `v-model`；保存、预览、导入导出由外层页面负责。各组件自己的配置面板在 FE-322。
import type { PrintFieldsDto, PrintLayoutV2 } from '@mes/api-client'
import type { FieldError } from '@mes/shared'
import { computed, ref } from 'vue'
import { useI18n } from 'vue-i18n'

import DesignerBandPanel from './DesignerBandPanel.vue'
import DesignerCanvas from './DesignerCanvas.vue'
import DesignerElementPanel from './DesignerElementPanel.vue'
import DesignerTemplatePanel from './DesignerTemplatePanel.vue'
import { canAdd, keyPart, ELEMENT_TYPES, PALETTE_DRAG_TYPE, type AlignKind } from './layout-ops'
import { printFieldName } from './print-fields'
import { resizeColumns } from './table-ops'
import { useDesigner, ZOOM_STEP } from './useDesigner'

const model = defineModel<PrintLayoutV2>({ required: true })
const props = defineProps<{ fields: PrintFieldsDto; errors: readonly FieldError[] }>()

const { t } = useI18n()
const designer = useDesigner(model, {
  // 动态列表默认 3 列（列名走多语言）
  decorate: (element) =>
    element.type === 'dynamicTable'
      ? {
          ...element,
          columns: resizeColumns([], 3, (n) => t('ui.kernel.print_designer.column_default', { n })),
        }
      : element,
})
const band = ref<'header' | 'footer' | null>(null)

const errorMap = computed(() => {
  const map = new Map<string, string>()
  for (const item of props.errors) {
    if (!map.has(item.field)) {
      map.set(item.field, t(item.messageKey, (item.args ?? {}) as Record<string, string | number>))
    }
  }
  return map
})

const fieldNames = computed(() => {
  const map = new Map<string, string>()
  const add = (list: PrintFieldsDto['fields']): void => {
    for (const field of list) {
      map.set(field.key, printFieldName(t, field))
      if (field.children) {
        add(field.children)
      }
    }
  }
  add(props.fields.fields)
  for (const detail of props.fields.details) {
    add(detail.fields)
  }
  add(props.fields.systemVariables ?? [])
  return map
})

const selectedIndex = computed(() =>
  designer.single.value ? designer.elements.value.indexOf(designer.single.value) : -1,
)
const multi = computed(() => designer.selected.value.length > 1)

const ALIGNS: AlignKind[] = [
  'left',
  'hcenter',
  'right',
  'top',
  'vmiddle',
  'bottom',
  'hdistribute',
  'vdistribute',
]

function onPaletteDrag(event: DragEvent, type: string): void {
  event.dataTransfer?.setData(PALETTE_DRAG_TYPE, type)
  if (event.dataTransfer) {
    event.dataTransfer.effectAllowed = 'copy'
  }
}

function patchBand(key: 'header' | 'footer', value: PrintLayoutV2['header']): void {
  designer.changeLayout({ ...model.value, [key]: value })
}

const zoomLabel = computed(() => `${Math.round(designer.zoom.value * 100)}%`)
const paperHint = computed(() => `${model.value.paper.widthMm} × ${model.value.paper.heightMm} mm`)

defineExpose({ designer })
</script>

<template>
  <div class="pd">
    <aside class="pd__palette">
      <div class="pd__title tw:font-bold tw:mb-ui-sm">
        {{ t('ui.kernel.print_designer.palette') }}
      </div>
      <div
        v-for="type in ELEMENT_TYPES"
        :key="type"
        class="pd__tool"
        :class="{ 'is-disabled': !canAdd(designer.elements.value, type) }"
        :data-tool="type"
        :draggable="canAdd(designer.elements.value, type)"
        @dragstart="onPaletteDrag($event, type)"
      >
        {{ t(`ui.kernel.print_designer.type.${keyPart(type)}`) }}
      </div>
      <div class="tw:text-ui-xs tw:text-muted tw:leading-[1.5] tw:mt-ui-sm">
        {{ t('ui.kernel.print_designer.palette_hint') }}
      </div>
    </aside>

    <section class="pd__main">
      <div class="pd__toolbar">
        <el-button-group>
          <el-button
            size="small"
            :disabled="!designer.canUndo.value"
            data-test="undo"
            @click="designer.undo()"
          >
            {{ t('ui.kernel.print_designer.undo') }}
          </el-button>
          <el-button
            size="small"
            :disabled="!designer.canRedo.value"
            data-test="redo"
            @click="designer.redo()"
          >
            {{ t('ui.kernel.print_designer.redo') }}
          </el-button>
        </el-button-group>
        <el-button-group v-if="multi">
          <el-button
            v-for="kind in ALIGNS"
            :key="kind"
            size="small"
            :disabled="kind.endsWith('distribute') && designer.selected.value.length < 3"
            :data-test="`align-${kind}`"
            @click="designer.align(kind)"
          >
            {{ t(`ui.kernel.print_designer.align.${kind}`) }}
          </el-button>
        </el-button-group>
        <el-button
          v-if="multi"
          size="small"
          type="danger"
          plain
          data-test="remove-selected"
          @click="designer.remove()"
        >
          {{ t('common.action.delete') }}
        </el-button>
        <span class="pd__spacer" />
        <span class="tw:text-ui-xs tw:text-muted" data-test="paper-hint">{{ paperHint }}</span>
        <el-button-group>
          <el-button
            size="small"
            data-test="zoom-out"
            @click="designer.setZoom(designer.zoom.value - ZOOM_STEP)"
            >{{ t('ui.kernel.print_designer.zoom_out') }}</el-button
          >
          <el-button size="small" disabled data-test="zoom">{{ zoomLabel }}</el-button>
          <el-button
            size="small"
            data-test="zoom-in"
            @click="designer.setZoom(designer.zoom.value + ZOOM_STEP)"
            >{{ t('ui.kernel.print_designer.zoom_in') }}</el-button
          >
        </el-button-group>
      </div>
      <DesignerCanvas
        class="pd__canvas"
        :designer="designer"
        :field-names="fieldNames"
        :band="band"
        @band="band = $event"
      />
    </section>

    <aside class="pd__props">
      <div class="pd__title tw:font-bold tw:mb-ui-sm">
        {{ t('ui.kernel.print_designer.properties') }}
      </div>
      <DesignerBandPanel
        v-if="band && model[band]"
        :band="band"
        :value="model[band]!"
        :fields="fields"
        :errors="errorMap"
        @change="patchBand(band, $event)"
        @remove="(patchBand(band, null), (band = null))"
      />
      <DesignerElementPanel
        v-else-if="designer.single.value"
        :element="designer.single.value"
        :elements="designer.elements.value"
        :fields="fields"
        :multi-image="model.mode === 'multiImage'"
        :errors="errorMap"
        :path="`elements[${selectedIndex}]`"
        @patch="designer.patch(designer.single.value.id, $event)"
        @reorder="designer.reorder(designer.single.value.id, $event)"
        @follow="designer.follow(designer.single.value.id, $event)"
        @remove="designer.remove([designer.single.value.id])"
      />
      <div v-else-if="multi" class="tw:text-ui-xs tw:text-muted" data-test="multi-hint">
        {{
          t('ui.kernel.print_designer.multi_selected', { count: designer.selected.value.length })
        }}
      </div>
      <DesignerTemplatePanel
        v-else
        :layout="model"
        :errors="errorMap"
        @change="designer.changeLayout($event)"
      />
      <div
        v-for="[path, message] in [...errorMap].filter(([path]) => path === 'elements')"
        :key="path"
        class="tw:text-ui-xs tw:text-danger"
      >
        {{ message }}
      </div>
    </aside>
  </div>
</template>

<style scoped>
@reference '../../app/styles/index.css';

.pd {
  @apply tw:grid tw:grid-cols-[160px_minmax(0,_1fr)_300px] tw:gap-ui-md tw:min-h-[520px];
}

.pd__palette,
.pd__props {
  @apply tw:min-w-0;
}

.pd__tool {
  @apply tw:mb-ui-xs tw:px-ui-sm tw:py-ui-xs tw:text-ui-sm tw:rounded tw:bg-white tw:cursor-grab tw:select-none tw:[border:1px_solid_#dcdfe6];
}

.pd__tool.is-disabled {
  @apply tw:opacity-50 tw:cursor-not-allowed;
}

.pd__main {
  @apply tw:flex tw:flex-col tw:min-w-0 tw:min-h-0;
}

.pd__toolbar {
  @apply tw:flex tw:flex-wrap tw:items-center tw:gap-ui-sm tw:mb-ui-sm;
}

.pd__spacer {
  @apply tw:flex-1;
}

.pd__canvas {
  @apply tw:flex-1 tw:max-h-[75vh];
}
</style>
