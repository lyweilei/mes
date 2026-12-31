// 设计器状态（FE-321）：选中集、缩放、撤销重做、剪贴板，以及对版面的各项操作。
// 版面由外层 `v-model` 持有；这里每次改动都生成新对象交回去（不可变），历史只存引用。
import type { PrintElementV2, PrintLayoutV2 } from '@mes/api-client'
import { computed, ref, shallowRef, toRaw, watch, type Ref } from 'vue'

import { createHistory } from './history'
import {
  alignElements,
  boundsOf,
  canAdd,
  createElement,
  DEFAULT_MARGIN,
  fitToArea,
  moveElements,
  pasteElements,
  removeElements,
  reorderElement,
  scaleTableTracks,
  setFollow,
  usableArea,
  type AlignKind,
  type ElementType,
  type Rect,
  type ZMove,
} from './layout-ops'

export const ZOOM_MIN = 0.1
export const ZOOM_MAX = 2
export const ZOOM_STEP = 0.1
/** 1 mm 在 100% 缩放下的屏幕像素数（96 dpi） */
export const PX_PER_MM = 96 / 25.4

export const clampZoom = (value: number): number =>
  Math.min(Math.max(Math.round(value * 10) / 10, ZOOM_MIN), ZOOM_MAX)

export interface DesignerOptions {
  /** 新建元素后的补充（如动态列表的默认列名要走多语言，纯函数层不管） */
  decorate?: (element: PrintElementV2) => PrintElementV2
}

export function useDesigner(layout: Ref<PrintLayoutV2>, options: DesignerOptions = {}) {
  const selection = ref<string[]>([])
  const zoom = ref(1)
  const history = createHistory(toRaw(layout.value))
  /** 与 `history` 同步的响应式标志（历史对象本身不是响应式的） */
  const canUndo = ref(false)
  const canRedo = ref(false)
  const clipboard = shallowRef<PrintElementV2[]>([])

  /** 自己交出去的版面；model 变成别的引用说明外层换了模板，要清空历史与选中 */
  // （外层 ref 会把版面包成响应式代理，比较与入栈都用原始对象）
  let emitted: PrintLayoutV2 = toRaw(layout.value)
  watch(layout, (value) => {
    const raw = toRaw(value)
    if (raw !== emitted) {
      history.reset(raw)
      emitted = raw
      selection.value = []
      sync()
    }
  })

  function sync(): void {
    canUndo.value = history.canUndo
    canRedo.value = history.canRedo
  }

  const area = computed(() => usableArea(layout.value))
  const paperWidth = computed(() => layout.value.paper.widthMm)
  const paperHeight = computed(() => layout.value.paper.heightMm)
  const background = computed(() => layout.value.paper.background ?? '#ffffff')
  const header = computed(() => layout.value.header ?? null)
  const footer = computed(() => layout.value.footer ?? null)
  /** 页眉 / 页脚在纸张上占的矩形（毫米）：页眉紧贴上边距，页脚紧贴下边距 */
  const headerRect = computed<Rect | null>(() => {
    const margin = layout.value.paper.margin ?? DEFAULT_MARGIN
    return header.value
      ? {
          x: margin.left,
          y: margin.top,
          width: Math.max(paperWidth.value - margin.left - margin.right, 0),
          height: header.value.heightMm ?? 15,
        }
      : null
  })
  const footerRect = computed<Rect | null>(() => {
    const margin = layout.value.paper.margin ?? DEFAULT_MARGIN
    const height = footer.value?.heightMm ?? 15
    return footer.value
      ? {
          x: margin.left,
          y: paperHeight.value - margin.bottom - height,
          width: Math.max(paperWidth.value - margin.left - margin.right, 0),
          height,
        }
      : null
  })
  const elements = computed(() => layout.value.elements)
  const selected = computed(() =>
    elements.value.filter((element) => selection.value.includes(element.id)),
  )
  /** 只选中一个时的那个元素 */
  const single = computed(() => (selected.value.length === 1 ? selected.value[0]! : null))

  // 动作都以「自己最后交出去的版面」为准：外层 v-model 要等下一次渲染才回传，连续的指针事件里 layout.value 可能还是旧的
  /** 应用新版面；`record = false` 用于拖动过程（结束时再 `commit`） */
  function set(next: PrintLayoutV2, record = true): void {
    emitted = next
    layout.value = next
    if (record) {
      history.push(next)
      sync()
    }
  }

  const setElements = (next: PrintElementV2[], record = true): void =>
    set({ ...emitted, elements: next }, record)

  /** 手势结束：把当前版面记为一步 */
  function commit(): void {
    history.push(emitted)
    sync()
  }

  function undo(): void {
    const previous = history.undo()
    if (previous) {
      emitted = previous
      layout.value = previous
      dropMissingSelection()
      sync()
    }
  }

  function redo(): void {
    const next = history.redo()
    if (next) {
      emitted = next
      layout.value = next
      dropMissingSelection()
      sync()
    }
  }

  function dropMissingSelection(): void {
    const ids = new Set(layout.value.elements.map((element) => element.id))
    selection.value = selection.value.filter((id) => ids.has(id))
  }

  // ── 选中 ──
  function select(id: string | null, additive = false): void {
    if (id === null) {
      selection.value = []
    } else if (additive) {
      selection.value = selection.value.includes(id)
        ? selection.value.filter((item) => item !== id)
        : [...selection.value, id]
    } else if (!selection.value.includes(id)) {
      selection.value = [id]
    }
  }

  const selectAll = (): void => {
    selection.value = emitted.elements.map((element) => element.id)
  }

  // ── 元素操作 ──
  function add(type: ElementType, at?: { x: number; y: number }): string | null {
    if (!canAdd(emitted.elements, type)) {
      return null
    }
    const created = createElement(type, emitted.elements, usableArea(emitted), at)
    const element = options.decorate ? options.decorate(created) : created
    setElements([...emitted.elements, element])
    selection.value = [element.id]
    return element.id
  }

  /** 更新一个元素（属性面板）；`record = false` 用于连续输入的中间值 */
  function patch(id: string, changes: Partial<PrintElementV2>, record = true): void {
    setElements(
      emitted.elements.map((element) =>
        element.id === id ? applyChanges(element, changes) : element,
      ),
      record,
    )
  }

  /** 静态表格改宽高时行列轨道要跟着等比缩放（校验要求轨道之和等于宽高）；调用方同时给了轨道则以调用方为准 */
  function applyChanges(element: PrintElementV2, changes: Partial<PrintElementV2>): PrintElementV2 {
    const next = { ...element, ...changes }
    const resized = changes.width !== undefined || changes.height !== undefined
    if (element.type !== 'staticTable' || !resized || changes.colWidths || changes.rowHeights) {
      return next
    }
    return scaleTableTracks(next, {
      x: element.x ?? 0,
      y: element.y ?? 0,
      width: element.width ?? 0,
      height: element.height ?? 0,
    })
  }

  function remove(ids: readonly string[] = selection.value): void {
    const deletable = ids.filter((id) => emitted.elements.some((element) => element.id === id))
    if (deletable.length === 0) {
      return
    }
    setElements(removeElements(emitted.elements, deletable))
    selection.value = selection.value.filter((id) => !deletable.includes(id))
  }

  /** 方向键微调（毫米）；锁定的不动 */
  function nudge(dx: number, dy: number): void {
    if (selection.value.length === 0) {
      return
    }
    setElements(moveElements(emitted.elements, selection.value, dx, dy, usableArea(emitted)))
  }

  function copy(): void {
    clipboard.value = JSON.parse(
      JSON.stringify(emitted.elements.filter((element) => selection.value.includes(element.id))),
    ) as PrintElementV2[]
  }

  function paste(): void {
    if (clipboard.value.length === 0) {
      return
    }
    const result = pasteElements(emitted.elements, clipboard.value, usableArea(emitted))
    if (result.added.length > 0) {
      setElements(result.elements)
      selection.value = result.added
    }
  }

  const duplicate = (): void => {
    copy()
    paste()
  }

  const align = (kind: AlignKind): void =>
    setElements(alignElements(emitted.elements, selection.value, kind))

  const reorder = (id: string, move: ZMove): void =>
    setElements(reorderElement(emitted.elements, id, move))

  const follow = (id: string, targetId: string | null): void =>
    setElements(setFollow(emitted.elements, id, targetId))

  /** 改纸张 / 页边距 / 页眉页脚后，落到可放置区域外的元素拉回区域内 */
  function changeLayout(next: PrintLayoutV2): void {
    set({ ...next, elements: fitToArea(next.elements, usableArea(next)) })
  }

  // ── 缩放 ──
  const setZoom = (value: number): void => {
    zoom.value = clampZoom(value)
  }
  const pxPerMm = computed(() => PX_PER_MM * zoom.value)

  /** 选中元素的外接矩形（毫米），用于画选中框 */
  const selectionBounds = computed<Rect | null>(() => {
    if (selected.value.length === 0) {
      return null
    }
    const rects = selected.value.map(boundsOf)
    const left = Math.min(...rects.map((rect) => rect.x))
    const top = Math.min(...rects.map((rect) => rect.y))
    return {
      x: left,
      y: top,
      width: Math.max(...rects.map((rect) => rect.x + rect.width)) - left,
      height: Math.max(...rects.map((rect) => rect.y + rect.height)) - top,
    }
  })

  return {
    selection,
    selected,
    single,
    selectionBounds,
    zoom,
    pxPerMm,
    area,
    paperWidth,
    paperHeight,
    background,
    header,
    footer,
    headerRect,
    footerRect,
    elements,
    canUndo,
    canRedo,
    clipboard,
    set,
    setElements,
    commit,
    undo,
    redo,
    select,
    selectAll,
    add,
    patch,
    remove,
    nudge,
    copy,
    paste,
    duplicate,
    align,
    reorder,
    follow,
    changeLayout,
    setZoom,
  }
}

export type Designer = ReturnType<typeof useDesigner>
