<script setup lang="ts">
// 画布上一个组件的示意渲染（FE-321）：尺寸与位置由外层按毫米换算后定位，这里只画内容。
// 真实排版以后端渲染为准（预览弹窗），这里只求「看得出是什么、占多大」。
import type { PrintElementV2 } from '@mes/api-client'
import { computed } from 'vue'
import { useI18n } from 'vue-i18n'

const props = defineProps<{
  element: PrintElementV2
  /** 字段键 → 显示名，用于把 `{{字段键}}` 显示成「[字段名]」 */
  fieldNames: ReadonlyMap<string, string>
  pxPerMm: number
}>()

const { t } = useI18n()

/** 内容里的占位符显示成 [字段名]；没有内容时显示提示 */
function shown(content: string | null | undefined): string {
  if (!content) {
    return ''
  }
  return content.replace(/\{\{\s*([^{}]+?)\s*\}\}/g, (_, key: string) => {
    const name = props.fieldNames.get(key)
    return `[${name ?? key}]`
  })
}

const textStyle = computed(() => ({
  fontSize: `${(props.element.fontSize ?? 12) * 0.3528 * props.pxPerMm}px`,
  fontWeight: props.element.bold ? 700 : 400,
  fontStyle: props.element.italic ? 'italic' : 'normal',
  textDecoration: props.element.underline ? 'underline' : 'none',
  textAlign: (props.element.align ?? 'left') as 'left' | 'center' | 'right',
  color: props.element.color ?? '#000000',
}))

const lineBox = computed(() => {
  // 相对外接矩形左上角（外层按外接矩形定位）
  const { x1, y1, x2, y2 } = props.element
  const left = Math.min(x1 ?? 0, x2 ?? 0)
  const top = Math.min(y1 ?? 0, y2 ?? 0)
  return { x1: (x1 ?? 0) - left, y1: (y1 ?? 0) - top, x2: (x2 ?? 0) - left, y2: (y2 ?? 0) - top }
})

const dash = computed(() => {
  const style = props.element.lineStyle
  const width = (props.element.borderWidth ?? 0.4) * props.pxPerMm
  return style === 'dashed'
    ? `${width * 4} ${width * 2}`
    : style === 'dotted'
      ? `${width} ${width * 2}`
      : undefined
})

const gridRows = computed(() => props.element.rowHeights ?? [])
const gridCols = computed(() => props.element.colWidths ?? [])
const columns = computed(() => props.element.columns ?? [])
</script>

<template>
  <div v-if="element.type === 'text'" class="de de--text" :style="textStyle">
    {{ shown(element.content) || t('ui.kernel.print_designer.text_placeholder') }}
  </div>

  <div v-else-if="element.type === 'qrcode'" class="de de--qr" :title="shown(element.content)">
    <svg viewBox="0 0 10 10" preserveAspectRatio="xMidYMid meet" aria-hidden="true">
      <path
        d="M0 0h4v4H0zM6 0h4v4H6zM0 6h4v4H0zM6 6h1v1H6zM8 6h2v1H8zM7 8h1v2H7zM9 8h1v2H9z"
        fill="currentColor"
      />
    </svg>
  </div>

  <div v-else-if="element.type === 'image'" class="de de--image">
    <span>{{ t('ui.kernel.print_designer.type.image') }}</span>
  </div>

  <div
    v-else-if="element.type === 'rect'"
    class="de de--rect"
    :style="{
      border: `${(element.borderWidth ?? 0.5) * pxPerMm}px ${element.lineStyle ?? 'solid'} ${element.borderColor ?? '#000000'}`,
      background: element.fill ?? 'transparent',
      borderRadius: `${(element.radius ?? 0) * pxPerMm}px`,
    }"
  />

  <svg v-else-if="element.type === 'line'" class="de de--line" aria-hidden="true">
    <line
      :x1="lineBox.x1 * pxPerMm"
      :y1="lineBox.y1 * pxPerMm"
      :x2="lineBox.x2 * pxPerMm"
      :y2="lineBox.y2 * pxPerMm"
      :stroke="element.borderColor ?? '#000000'"
      :stroke-width="Math.max((element.borderWidth ?? 0.4) * pxPerMm, 1)"
      :stroke-dasharray="dash"
    />
  </svg>

  <table v-else-if="element.type === 'staticTable'" class="de de--table">
    <tbody>
      <tr
        v-for="(rowHeight, r) in gridRows"
        :key="r"
        :style="{ height: `${rowHeight * pxPerMm}px` }"
      >
        <td
          v-for="(colWidth, c) in gridCols"
          :key="c"
          :style="{
            width: `${colWidth * pxPerMm}px`,
            fontSize: `${(element.cells?.[r]?.[c]?.fontSize ?? 14) * 0.3528 * pxPerMm}px`,
            textAlign: (element.cells?.[r]?.[c]?.align ?? 'left') as 'left',
          }"
        >
          {{ shown(element.cells?.[r]?.[c]?.content) }}
        </td>
      </tr>
    </tbody>
  </table>

  <table v-else-if="element.type === 'dynamicTable'" class="de de--table">
    <thead>
      <tr :style="{ height: `${(element.rowHeight ?? 8) * pxPerMm}px` }">
        <th v-if="element.showIndex">{{ t('ui.kernel.print_designer.index') }}</th>
        <th v-for="(column, index) in columns" :key="index">{{ column.title }}</th>
        <th v-if="columns.length === 0">{{ t('ui.kernel.print_designer.type.dynamic_table') }}</th>
      </tr>
    </thead>
    <tbody>
      <tr :style="{ height: `${(element.rowHeight ?? 8) * pxPerMm}px` }">
        <td v-if="element.showIndex">1</td>
        <td v-for="(column, index) in columns" :key="index">{{ shown(column.content) }}</td>
        <td v-if="columns.length === 0" />
      </tr>
    </tbody>
  </table>
</template>

<style scoped>
@reference '../../app/styles/index.css';

.de {
  @apply tw:w-full tw:h-full tw:overflow-hidden tw:select-none;
}

.de--text {
  @apply tw:whitespace-pre-wrap tw:break-all tw:leading-[1.2];
}

.de--qr {
  @apply tw:flex tw:items-center tw:justify-center tw:text-[#333];
}

.de--image {
  @apply tw:flex tw:items-center tw:justify-center tw:text-ui-xs tw:text-muted tw:bg-[#f2f3f5] tw:[border:1px_dashed_#c0c4cc];
}

.de--line {
  @apply tw:overflow-visible;
}

.de--table {
  @apply tw:border-collapse tw:table-fixed;
}

.de--table td,
.de--table th {
  @apply tw:[border:1px_solid_#333] tw:p-0 tw:px-[2px] tw:overflow-hidden tw:whitespace-nowrap tw:text-[10px];
}

.de--table th {
  @apply tw:bg-[#f0f0f0] tw:font-bold;
}
</style>
