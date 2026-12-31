<script setup lang="ts">
// 设计器画布（FE-321）：纸张按毫米换算成像素显示，带标尺与网格；
// 拖动 / 缩放 / 线条端点 / 框选 / 吸附参考线 / 键盘操作 / 从组件库拖入。组件只能拖入，不做点击添加。
import type { PrintElementV2 } from '@mes/api-client'
import { computed, ref } from 'vue'
import { useI18n } from 'vue-i18n'

import DesignerElementView from './DesignerElementView.vue'
import {
  boundsOf,
  ELEMENT_TYPES,
  PALETTE_DRAG_TYPE,
  type ElementType,
  type Handle,
  type Rect,
} from './layout-ops'
import { useCanvasGestures } from './useCanvasGestures'
import type { Designer } from './useDesigner'

const props = defineProps<{
  designer: Designer
  fieldNames: ReadonlyMap<string, string>
  /** 当前选中的是页眉 / 页脚（点击画布上的区域进入各自属性） */
  band: 'header' | 'footer' | null
}>()
const emit = defineEmits<{ band: [value: 'header' | 'footer' | null] }>()

const { t } = useI18n()
const designer = props.designer
const paper = ref<HTMLElement | null>(null)

const ppm = designer.pxPerMm

const paperSize = computed(() => ({ w: designer.paperWidth.value, h: designer.paperHeight.value }))

const px = (mm: number): number => mm * ppm.value

const root = ref<HTMLElement | null>(null)
const { guides, marquee, onElementDown, onHandleDown, onLineEndDown, onPaperDown, onKeydown } =
  useCanvasGestures(designer, paper, root, (value) => emit('band', value))

const elementList = computed(() =>
  [...designer.elements.value].sort((a, b) => (a.z ?? 0) - (b.z ?? 0)),
)
const selectedIds = computed(() => new Set(designer.selection.value))
const single = computed(() => designer.single.value)

const boxStyle = (rect: Rect, minPx = 0) => ({
  left: `${px(rect.x)}px`,
  top: `${px(rect.y)}px`,
  width: `${Math.max(px(rect.width), minPx)}px`,
  height: `${Math.max(px(rect.height), minPx)}px`,
})

const elementStyle = (element: PrintElementV2) => {
  const rect = boundsOf(element)
  // 线条没有宽或高时给一个可点击的最小命中区
  const style = boxStyle(rect, element.type === 'line' ? 8 : 0)
  return element.type === 'line'
    ? { ...style, left: `${px(rect.x) - 4}px`, top: `${px(rect.y) - 4}px` }
    : style
}

const HANDLES: Handle[] = ['nw', 'n', 'ne', 'e', 'se', 's', 'sw', 'w']
const handleStyle = (handle: Handle) => {
  const left = handle.includes('w') ? '0%' : handle.includes('e') ? '100%' : '50%'
  const top = handle.includes('n') ? '0%' : handle.includes('s') ? '100%' : '50%'
  return { left, top }
}

// ── 从组件库拖入 ──

function onDragOver(event: DragEvent): void {
  if (event.dataTransfer?.types.includes(PALETTE_DRAG_TYPE)) {
    event.preventDefault()
    event.dataTransfer.dropEffect = 'copy'
  }
}

function onDrop(event: DragEvent): void {
  const type = event.dataTransfer?.getData(PALETTE_DRAG_TYPE) as ElementType | undefined
  if (!type || !(ELEMENT_TYPES as readonly string[]).includes(type) || !paper.value) {
    return
  }
  event.preventDefault()
  const rect = paper.value.getBoundingClientRect()
  emit('band', null)
  designer.add(type, {
    x: (event.clientX - rect.left) / ppm.value,
    y: (event.clientY - rect.top) / ppm.value,
  })
}

// ── 标尺 ──
const hTicks = computed(() =>
  Array.from({ length: Math.floor(paperSize.value.w / 10) + 1 }, (_, i) => i * 10),
)
const vTicks = computed(() =>
  Array.from({ length: Math.floor(paperSize.value.h / 10) + 1 }, (_, i) => i * 10),
)
const gridStyle = computed(() => ({
  backgroundImage:
    'linear-gradient(to right, rgba(0,0,0,0.06) 1px, transparent 1px), linear-gradient(to bottom, rgba(0,0,0,0.06) 1px, transparent 1px)',
  backgroundSize: `${px(10)}px ${px(10)}px`,
}))
</script>

<template>
  <div
    ref="root"
    class="dc"
    tabindex="0"
    data-test="canvas"
    :aria-label="t('ui.kernel.print_designer.canvas')"
    @keydown="onKeydown"
  >
    <div class="dc__stage">
      <div
        class="dc__ruler dc__ruler--h"
        :style="{ width: `${px(paperSize.w)}px` }"
        aria-hidden="true"
      >
        <span v-for="tick in hTicks" :key="tick" :style="{ left: `${px(tick)}px` }">{{
          tick
        }}</span>
      </div>
      <div
        class="dc__ruler dc__ruler--v"
        :style="{ height: `${px(paperSize.h)}px` }"
        aria-hidden="true"
      >
        <span v-for="tick in vTicks" :key="tick" :style="{ top: `${px(tick)}px` }">{{ tick }}</span>
      </div>

      <div
        ref="paper"
        class="dc__paper"
        data-test="paper"
        :style="{
          width: `${px(paperSize.w)}px`,
          height: `${px(paperSize.h)}px`,
          background: designer.background.value,
          ...gridStyle,
        }"
        @pointerdown="onPaperDown"
        @dragover="onDragOver"
        @drop="onDrop"
      >
        <!-- 可放置区域（页边距内、页眉页脚之间） -->
        <div class="dc__area" :style="boxStyle(designer.area.value)" />

        <div
          v-if="designer.header.value"
          class="dc__band dc__band--header"
          :class="{ 'is-active': band === 'header' }"
          data-test="band-header"
          :style="boxStyle(designer.headerRect.value!)"
          @pointerdown.stop="(designer.select(null), emit('band', 'header'))"
        >
          {{ t('ui.kernel.print_designer.header') }}
        </div>
        <div
          v-if="designer.footer.value"
          class="dc__band dc__band--footer"
          :class="{ 'is-active': band === 'footer' }"
          data-test="band-footer"
          :style="boxStyle(designer.footerRect.value!)"
          @pointerdown.stop="(designer.select(null), emit('band', 'footer'))"
        >
          {{ t('ui.kernel.print_designer.footer') }}
        </div>

        <div
          v-for="element in elementList"
          :key="element.id"
          class="dc__el"
          :class="{ 'is-selected': selectedIds.has(element.id), 'is-locked': element.locked }"
          :data-element="element.id"
          :style="{ ...elementStyle(element), zIndex: (element.z ?? 0) + 1 }"
          @pointerdown.stop="onElementDown($event, element)"
        >
          <DesignerElementView :element="element" :field-names="fieldNames" :px-per-mm="ppm" />
        </div>

        <!-- 选中框与手柄 -->
        <template v-if="designer.selectionBounds.value">
          <div class="dc__sel" :style="boxStyle(designer.selectionBounds.value)">
            <template v-if="single && !single.locked && single.type !== 'line'">
              <i
                v-for="handle in HANDLES"
                :key="handle"
                class="dc__handle"
                :class="`dc__handle--${handle}`"
                :data-handle="handle"
                :style="handleStyle(handle)"
                @pointerdown="onHandleDown($event, handle)"
              />
            </template>
          </div>
          <template v-if="single && !single.locked && single.type === 'line'">
            <i
              class="dc__end"
              data-end="0"
              :style="{ left: `${px(single.x1 ?? 0)}px`, top: `${px(single.y1 ?? 0)}px` }"
              @pointerdown="onLineEndDown($event, 0)"
            />
            <i
              class="dc__end"
              data-end="1"
              :style="{ left: `${px(single.x2 ?? 0)}px`, top: `${px(single.y2 ?? 0)}px` }"
              @pointerdown="onLineEndDown($event, 1)"
            />
          </template>
        </template>

        <div
          v-for="guide in guides"
          :key="`${guide.axis}${guide.at}`"
          class="dc__guide"
          :class="`dc__guide--${guide.axis}`"
          :style="guide.axis === 'x' ? { left: `${px(guide.at)}px` } : { top: `${px(guide.at)}px` }"
        />
        <div v-if="marquee" class="dc__marquee" :style="boxStyle(marquee)" />
      </div>
    </div>
  </div>
</template>

<style scoped>
@reference '../../app/styles/index.css';

.dc {
  @apply tw:overflow-auto tw:bg-[#eceef2] tw:p-ui-md tw:outline-none tw:min-h-0;
}

.dc__stage {
  @apply tw:relative tw:inline-block tw:pl-[22px] tw:pt-[18px];
}

.dc__ruler {
  @apply tw:absolute tw:bg-[#fafafa] tw:text-[9px] tw:text-muted tw:select-none;
}

.dc__ruler--h {
  @apply tw:left-[22px] tw:top-0 tw:h-[18px] tw:[border-bottom:1px_solid_#d0d3d9];
}

.dc__ruler--v {
  @apply tw:left-0 tw:top-[18px] tw:w-[22px] tw:[border-right:1px_solid_#d0d3d9];
}

.dc__ruler span {
  @apply tw:absolute;
}

.dc__ruler--h span {
  @apply tw:top-[3px] tw:pl-[2px] tw:[border-left:1px_solid_#9aa0aa] tw:h-[12px] tw:leading-[10px];
}

.dc__ruler--v span {
  @apply tw:left-[2px] tw:pt-[1px] tw:[border-top:1px_solid_#9aa0aa] tw:w-[18px];
}

.dc__paper {
  @apply tw:relative tw:shadow-md tw:overflow-hidden;
}

.dc__area {
  @apply tw:absolute tw:pointer-events-none tw:[border:1px_dashed_#c8ccd4];
}

.dc__band {
  @apply tw:absolute tw:flex tw:items-center tw:justify-center tw:bg-[rgba(64,158,255,0.06)] tw:text-ui-xs tw:text-muted tw:cursor-pointer tw:[border:1px_dashed_#9ec5f6];
}

.dc__band.is-active {
  @apply tw:bg-[rgba(64,158,255,0.16)] tw:[border-style:solid];
}

.dc__el {
  @apply tw:absolute tw:cursor-move;
}

.dc__el.is-locked {
  @apply tw:cursor-default;
}

.dc__el:hover {
  @apply tw:outline tw:outline-1 tw:outline-[rgba(64,158,255,0.5)];
}

.dc__sel {
  @apply tw:absolute tw:pointer-events-none tw:z-[10000] tw:[outline:1px_solid_#409eff];
}

.dc__handle {
  @apply tw:absolute tw:w-[8px] tw:h-[8px] tw:-ml-[4px] tw:-mt-[4px] tw:bg-white tw:[border:1px_solid_#409eff] tw:pointer-events-auto;
}

.dc__handle--n,
.dc__handle--s {
  @apply tw:cursor-ns-resize;
}

.dc__handle--e,
.dc__handle--w {
  @apply tw:cursor-ew-resize;
}

.dc__handle--nw,
.dc__handle--se {
  @apply tw:cursor-nwse-resize;
}

.dc__handle--ne,
.dc__handle--sw {
  @apply tw:cursor-nesw-resize;
}

.dc__end {
  @apply tw:absolute tw:z-[10001] tw:w-[10px] tw:h-[10px] tw:-ml-[5px] tw:-mt-[5px] tw:rounded-full tw:bg-white tw:cursor-crosshair tw:[border:2px_solid_#409eff];
}

.dc__guide {
  @apply tw:absolute tw:pointer-events-none tw:z-[10002] tw:bg-[#f56c6c];
}

.dc__guide--x {
  @apply tw:top-0 tw:bottom-0 tw:w-px;
}

.dc__guide--y {
  @apply tw:left-0 tw:right-0 tw:h-px;
}

.dc__marquee {
  @apply tw:absolute tw:pointer-events-none tw:z-[10003] tw:bg-[rgba(64,158,255,0.12)] tw:[border:1px_solid_#409eff];
}
</style>
