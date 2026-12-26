<script setup lang="ts">
// 设计画布（FE-301）：按纸张毫米尺寸画出页眉 / 正文 / 页脚三个区域，元素是绝对定位的方块，
// 可拖动移动、拖右下角缩放、键盘方向键微调（1 毫米，Shift 为 5）；从工具栏拖入新元素。
// 画布只发出变更事件，版面状态由 PrintDesigner 持有。
import type { PrintElement, PrintLayout } from '@mes/api-client'
import { computed, onBeforeUnmount, ref } from 'vue'
import { useI18n } from 'vue-i18n'

import PrintElementView from './PrintElementView.vue'
import {
  bandHeight,
  BANDS,
  displayHeight,
  moveElement,
  PALETTE_DRAG_TYPE,
  printArea,
  resizeElement,
  type Band,
  type ElementType,
} from './layout-model'

const props = defineProps<{
  layout: PrintLayout
  selectedId: string | null
  /** 每毫米的像素数 */
  scale: number
  /** 字段键 → 显示名，用来在画布上显示字段名而不是键 */
  fieldNames: ReadonlyMap<string, string>
}>()

const emit = defineEmits<{
  select: [id: string | null]
  change: [element: PrintElement]
  remove: [id: string]
  add: [payload: { type: ElementType; band: Band; x: number; y: number }]
}>()

const { t } = useI18n()

const area = computed(() => printArea(props.layout.paper))
const bands = computed(() =>
  BANDS.filter((band) => band === 'body' || bandHeight(area.value, band) > 0),
)
const px = (mm: number): string => `${mm * props.scale}px`
const SNAP_MM = 0.5
const snap = (mm: number): number => Math.round(mm / SNAP_MM) * SNAP_MM

const pageStyle = computed(() => ({
  width: px(area.value.contentWidth),
  padding: px(area.value.margin),
}))
const bandStyle = (band: Band) => ({
  width: px(area.value.contentWidth),
  height: px(bandHeight(area.value, band)),
})

function elementsOf(band: Band): PrintElement[] {
  return props.layout.elements.filter((element) => element.band === band)
}

function elementStyle(element: PrintElement) {
  return {
    left: px(element.x),
    top: px(element.y),
    width: px(element.width),
    height: px(Math.max(displayHeight(element), 0.5)),
    fontSize: `${(element.fontSize ?? 10) * 0.3528 * props.scale}px`,
    fontWeight: element.bold ? 'bold' : 'normal',
    textAlign: (element.align ?? 'left') as 'left' | 'center' | 'right',
  }
}

// ---- 拖动 / 缩放 ----

interface Gesture {
  kind: 'move' | 'resize'
  element: PrintElement
  startX: number
  startY: number
}
let gesture: Gesture | null = null
const dragging = ref(false)

function startGesture(event: MouseEvent, element: PrintElement, kind: Gesture['kind']): void {
  if (event.button !== 0) {
    return
  }
  event.preventDefault()
  event.stopPropagation()
  // preventDefault 会阻止获得焦点，键盘微调 / 删除依赖元素自身的焦点
  ;(event.currentTarget as HTMLElement | null)?.closest<HTMLElement>('.pd-el')?.focus()
  emit('select', element.id)
  gesture = { kind, element, startX: event.clientX, startY: event.clientY }
  dragging.value = true
  window.addEventListener('mousemove', onMouseMove)
  window.addEventListener('mouseup', endGesture)
}

function onMouseMove(event: MouseEvent): void {
  if (!gesture) {
    return
  }
  const dx = snap((event.clientX - gesture.startX) / props.scale)
  const dy = snap((event.clientY - gesture.startY) / props.scale)
  const next =
    gesture.kind === 'move'
      ? moveElement(gesture.element, dx, dy, area.value)
      : resizeElement(gesture.element, dx, dy, area.value)
  emit('change', next)
}

function endGesture(): void {
  gesture = null
  dragging.value = false
  window.removeEventListener('mousemove', onMouseMove)
  window.removeEventListener('mouseup', endGesture)
}

onBeforeUnmount(endGesture)

function onKeydown(event: KeyboardEvent, element: PrintElement): void {
  const step = event.shiftKey ? 5 : 1
  const moves: Record<string, [number, number]> = {
    ArrowLeft: [-step, 0],
    ArrowRight: [step, 0],
    ArrowUp: [0, -step],
    ArrowDown: [0, step],
  }
  const move = moves[event.key]
  if (move) {
    event.preventDefault()
    emit('change', moveElement(element, move[0], move[1], area.value))
  } else if (event.key === 'Delete' || event.key === 'Backspace') {
    event.preventDefault()
    emit('remove', element.id)
  }
}

// ---- 从工具栏拖入 ----

function onDrop(event: DragEvent, band: Band): void {
  const type = event.dataTransfer?.getData(PALETTE_DRAG_TYPE)
  if (!type) {
    return
  }
  event.preventDefault()
  const rect = (event.currentTarget as HTMLElement).getBoundingClientRect()
  emit('add', {
    type: type as ElementType,
    band,
    x: snap((event.clientX - rect.left) / props.scale),
    y: snap((event.clientY - rect.top) / props.scale),
  })
}

function onDragOver(event: DragEvent): void {
  if (event.dataTransfer?.types.includes(PALETTE_DRAG_TYPE)) {
    event.preventDefault()
  }
}
</script>

<template>
  <div
    class="pd-canvas"
    :class="{ 'pd-canvas--dragging': dragging }"
    @mousedown="emit('select', null)"
  >
    <div
      class="pd-page tw:box-content tw:m-[0_auto] tw:[background:var(--el-bg-color)] tw:[box-shadow:var(--el-box-shadow-light)]"
      :style="pageStyle"
      data-test="page"
    >
      <div
        v-for="band in bands"
        :key="band"
        class="pd-band"
        :class="`pd-band--${band}`"
        :style="bandStyle(band)"
        :data-band="band"
        @dragover="onDragOver"
        @drop="onDrop($event, band)"
      >
        <span
          class="pd-band__name tw:absolute tw:right-[2px] tw:bottom-[2px] tw:text-ui-xs tw:text-placeholder tw:pointer-events-none"
          >{{ t(`ui.kernel.print_design.band.${band}`) }}</span
        >
        <div
          v-for="element in elementsOf(band)"
          :key="element.id"
          class="pd-el"
          :class="[
            `pd-el--${element.type}`,
            { [`pd-el--line-${element.shape ?? 'horizontal'}`]: element.type === 'line' },
            { 'pd-el--selected': element.id === selectedId },
          ]"
          :style="elementStyle(element)"
          :data-element="element.id"
          tabindex="0"
          @mousedown="startGesture($event, element, 'move')"
          @keydown="onKeydown($event, element)"
        >
          <PrintElementView :element="element" :field-names="fieldNames" />
          <i
            v-if="element.id === selectedId"
            class="pd-el__handle"
            data-test="resize"
            @mousedown="startGesture($event, element, 'resize')"
          />
        </div>
      </div>
    </div>
  </div>
</template>

<style scoped>
@reference '../../app/styles/index.css';

.pd-canvas {
  @apply tw:overflow-auto tw:p-ui-md tw:[background:var(--el-fill-color)];
}

.pd-canvas--dragging {
  @apply tw:select-none;
}

.pd-band {
  @apply tw:relative tw:box-border tw:[outline:1px_dashed_var(--el-border-color)];
}

.pd-el {
  @apply tw:absolute tw:box-border tw:overflow-hidden tw:leading-[1.2] tw:cursor-move tw:[outline:1px_solid_var(--el-border-color-lighter)];
}

.pd-el--selected {
  @apply tw:overflow-visible tw:[outline:2px_solid_var(--el-color-primary)];
}

.pd-el--text,
.pd-el--field {
  /* 与 PDF 一致：保留换行，超出元素宽度时折行 */
  @apply tw:[overflow-wrap:anywhere] tw:whitespace-pre-wrap;
}

.pd-el--line {
  @apply tw:[outline:none];
}

/* 与后端 DrawLine 一致：横线是元素底边的细线，竖线是左边的细线，矩形是边框 */
.pd-el--line-horizontal {
  @apply tw:[border-bottom:1px_solid_var(--el-text-color-primary)];
}

.pd-el--line-vertical {
  @apply tw:[border-left:1px_solid_var(--el-text-color-primary)];
}

.pd-el--line-rect {
  @apply tw:[border:1px_solid_var(--el-text-color-primary)];
}

.pd-el__handle {
  @apply tw:absolute tw:right-[-4px] tw:bottom-[-4px] tw:w-[8px] tw:h-[8px] tw:cursor-nwse-resize tw:[background:var(--el-color-primary)];
}
</style>
