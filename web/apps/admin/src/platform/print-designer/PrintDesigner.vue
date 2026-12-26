<script setup lang="ts">
// 打印模板设计器（FE-301，F-K08）：工具栏（文本 / 字段 / 明细表 / 条码二维码 / 图片 / 线框，可点击或拖入画布）、
// 纸张与页眉页脚设置、所见即所得画布、选中元素的属性面板。版面是 `v-model`，保存与预览由外层页面负责。
import type { PrintElement, PrintFieldsDto, PrintLayout } from '@mes/api-client'
import type { FieldError } from '@mes/shared'
import { computed, ref } from 'vue'
import { useI18n } from 'vue-i18n'

import PrintCanvas from './PrintCanvas.vue'
import PrintElementProps from './PrintElementProps.vue'
import PrintPaperForm from './PrintPaperForm.vue'
import {
  BANDS,
  bandHeight,
  createElement,
  ELEMENT_TYPES,
  fitElement,
  MAX_ELEMENTS,
  PALETTE_DRAG_TYPE,
  printArea,
  type Band,
  type ElementType,
} from './layout-model'
import { printFieldName } from './print-fields'

const model = defineModel<PrintLayout>({ required: true })
const props = defineProps<{
  fields: PrintFieldsDto
  errors: readonly FieldError[]
}>()

const { t } = useI18n()

const selectedId = ref<string | null>(null)
const scale = ref(3)

const area = computed(() => printArea(model.value.paper))
const bands = computed<Band[]>(() =>
  BANDS.filter((band) => band === 'body' || bandHeight(area.value, band) > 0),
)
const selectedIndex = computed(() =>
  model.value.elements.findIndex((element) => element.id === selectedId.value),
)
const selected = computed<PrintElement | null>(
  () => model.value.elements[selectedIndex.value] ?? null,
)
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
  for (const field of props.fields.fields) {
    map.set(field.key, printFieldName(t, field))
  }
  for (const detail of props.fields.details) {
    for (const field of detail.fields) {
      if (!map.has(field.key)) {
        map.set(field.key, printFieldName(t, field))
      }
    }
  }
  return map
})
/** 与元素无关的版面级错误（纸张、元素数量、表格个数） */
const layoutErrors = computed(() =>
  [...errorMap.value].filter(([path]) => path.startsWith('paper.') || path === 'elements'),
)

const hasTable = computed(() => model.value.elements.some((element) => element.type === 'table'))
const atLimit = computed(() => model.value.elements.length >= MAX_ELEMENTS)

function setElements(elements: PrintElement[]): void {
  model.value = { ...model.value, elements }
}

function add(type: ElementType, band: Band = 'body', at?: { x: number; y: number }): void {
  if (atLimit.value || (type === 'table' && hasTable.value)) {
    return
  }
  const element = createElement(type, band, model.value.elements, area.value, at)
  setElements([...model.value.elements, element])
  selectedId.value = element.id
}

function onChange(element: PrintElement): void {
  setElements(
    model.value.elements.map((item) =>
      item.id === element.id ? fitElement(element, area.value) : item,
    ),
  )
}

function remove(id: string): void {
  setElements(model.value.elements.filter((element) => element.id !== id))
  if (selectedId.value === id) {
    selectedId.value = null
  }
}

function onPaletteDrag(event: DragEvent, type: ElementType): void {
  event.dataTransfer?.setData(PALETTE_DRAG_TYPE, type)
  if (event.dataTransfer) {
    event.dataTransfer.effectAllowed = 'copy'
  }
}

const disabledType = (type: ElementType): boolean =>
  atLimit.value || (type === 'table' && hasTable.value)
</script>

<template>
  <div class="pd">
    <div class="pd__palette">
      <div class="pd__title tw:m-[var(--el-spacing-sm,_8px)_0] tw:font-bold">
        {{ t('ui.kernel.print_design.palette') }}
      </div>
      <el-button
        v-for="type in ELEMENT_TYPES"
        :key="type"
        class="pd__tool"
        :disabled="disabledType(type)"
        :data-tool="type"
        draggable="true"
        @click="add(type)"
        @dragstart="onPaletteDrag($event, type)"
      >
        {{ t(`ui.kernel.print_design.type.${type}`) }}
      </el-button>
      <div class="pd__hint tw:text-ui-xs tw:leading-[1.5] tw:text-muted">
        {{ t('ui.kernel.print_design.palette_hint') }}
      </div>

      <div class="pd__title tw:m-[var(--el-spacing-sm,_8px)_0] tw:font-bold">
        {{ t('ui.kernel.print_design.paper') }}
      </div>
      <PrintPaperForm v-model="model" v-model:scale="scale" :errors="errorMap" />
      <div
        v-for="[path, message] in layoutErrors"
        :key="path"
        class="pd__error tw:text-ui-xs tw:text-danger"
      >
        {{ message }}
      </div>
    </div>

    <PrintCanvas
      class="pd__canvas"
      :layout="model"
      :selected-id="selectedId"
      :scale="scale"
      :field-names="fieldNames"
      @select="selectedId = $event"
      @change="onChange"
      @remove="remove"
      @add="add($event.type, $event.band, { x: $event.x, y: $event.y })"
    />

    <div class="pd__props">
      <div class="pd__title tw:m-[var(--el-spacing-sm,_8px)_0] tw:font-bold">
        {{ t('ui.kernel.print_design.properties') }}
      </div>
      <PrintElementProps
        v-if="selected"
        :element="selected"
        :fields="fields"
        :bands="bands"
        :path="`elements[${selectedIndex}]`"
        :errors="errorMap"
        @update="onChange"
        @remove="remove(selected.id)"
      />
      <div v-else class="pd__hint tw:text-ui-xs tw:leading-[1.5] tw:text-muted">
        {{ t('ui.kernel.print_design.select_hint') }}
      </div>
    </div>
  </div>
</template>

<style scoped>
@reference '../../app/styles/index.css';

.pd {
  @apply tw:grid tw:grid-cols-[240px_minmax(0,_1fr)_340px] tw:gap-ui-md tw:min-h-[480px];
}

.pd__palette,
.pd__props {
  @apply tw:min-w-0;
}

.pd__canvas {
  @apply tw:max-h-[720px];
}

.pd__tool {
  @apply tw:w-[calc(50%_-_6px)] tw:m-[0_4px_4px_0];
}
</style>
