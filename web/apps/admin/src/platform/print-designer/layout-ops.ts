// 打印设计器的版面运算（FE-321，v2）：全部是不依赖界面的纯函数，输入输出都是不可变数据，便于测试。
// 坐标单位毫米，原点在纸张左上角；线条用 x1/y1/x2/y2，其余元素用 x/y/width/height。
import type { PrintElementV2, PrintLayoutV2 } from '@mes/api-client'

export const ELEMENT_TYPES = [
  'text',
  'qrcode',
  'line',
  'image',
  'rect',
  'staticTable',
  'dynamicTable',
] as const
export type ElementType = (typeof ELEMENT_TYPES)[number]

export const MAX_ELEMENTS = 200
/** 资源键片段：组件类型 / 纸张预设转小写蛇形（资源键只允许小写字母、数字、下划线） */
export const keyPart = (value: string): string =>
  value.replace(/([A-Z])/g, (letter) => `_${letter.toLowerCase()}`).replace(/^_/, '')

/** 组件库拖拽的数据类型 */
export const PALETTE_DRAG_TYPE = 'application/x-mes-print-element'
export const MAX_TEMPLATE_NAME_LENGTH = 50
/** 每个模板至多一个动态列表 */
export const MAX_DYNAMIC_TABLES = 1
/** 能被「位置跟随」的目标类型（图片与二维码之间不能互相跟随） */
export const FOLLOW_TARGET_TYPES: readonly string[] = [
  'text',
  'line',
  'rect',
  'staticTable',
  'dynamicTable',
]
export const FOLLOWER_TYPES: readonly string[] = ['qrcode', 'image']

export interface Rect {
  x: number
  y: number
  width: number
  height: number
}

/** 取到 0.01 mm，避免浮点累计误差 */
export const round = (value: number): number => Math.round(value * 100) / 100

export const PAPER_PRESETS: Record<string, readonly [number, number]> = {
  A4: [210, 297],
  third: [241, 93],
  half: [241, 140],
  '30x40': [30, 40],
  '80x60': [80, 60],
  '60x40': [60, 40],
  '70x40': [70, 40],
}
export const PAPER_SIZES = [...Object.keys(PAPER_PRESETS), 'custom'] as const

export const DEFAULT_MARGIN = { top: 10, bottom: 10, left: 10, right: 10 }

export function emptyLayoutV2(): PrintLayoutV2 {
  return {
    version: 2,
    paper: { size: 'A4', widthMm: 210, heightMm: 297, orientation: 'portrait' },
    elements: [],
  }
}

/** 选预设纸张：宽高按方向取（横向互换）；自定义保留当前宽高 */
export function applyPaperSize(
  paper: PrintLayoutV2['paper'],
  size: string,
  orientation = paper.orientation ?? 'portrait',
): PrintLayoutV2['paper'] {
  const standard = PAPER_PRESETS[size]
  if (!standard) {
    return { ...paper, size, orientation }
  }
  const [w, h] = standard
  return {
    ...paper,
    size,
    orientation,
    widthMm: orientation === 'landscape' ? h : w,
    heightMm: orientation === 'landscape' ? w : h,
  }
}

/** 切换方向：宽高互换（自定义纸张也一样） */
export function applyOrientation(
  paper: PrintLayoutV2['paper'],
  orientation: string,
): PrintLayoutV2['paper'] {
  if ((paper.orientation ?? 'portrait') === orientation) {
    return paper
  }
  return { ...paper, orientation, widthMm: paper.heightMm, heightMm: paper.widthMm }
}

export const isLine = (element: PrintElementV2): boolean => element.type === 'line'

/** 元素外接矩形（线条取两端点的范围） */
export function boundsOf(element: PrintElementV2): Rect {
  if (isLine(element)) {
    const x1 = element.x1 ?? 0
    const x2 = element.x2 ?? 0
    const y1 = element.y1 ?? 0
    const y2 = element.y2 ?? 0
    return {
      x: Math.min(x1, x2),
      y: Math.min(y1, y2),
      width: Math.abs(x2 - x1),
      height: Math.abs(y2 - y1),
    }
  }
  return {
    x: element.x ?? 0,
    y: element.y ?? 0,
    width: element.width ?? 0,
    height: element.height ?? 0,
  }
}

/** 可放置组件的区域：纸张去掉页边距与页眉页脚 */
export function usableArea(layout: PrintLayoutV2): Rect {
  const margin = layout.paper.margin ?? DEFAULT_MARGIN
  const header = layout.header?.heightMm ?? 0
  const footer = layout.footer?.heightMm ?? 0
  return {
    x: margin.left,
    y: margin.top + header,
    width: Math.max(layout.paper.widthMm - margin.left - margin.right, 0),
    height: Math.max(layout.paper.heightMm - margin.top - margin.bottom - header - footer, 0),
  }
}

export const MIN_SIZE = 2

interface TypeDefaults {
  width: number
  height: number
}
const DEFAULT_SIZES: Record<ElementType, TypeDefaults> = {
  text: { width: 40, height: 8 },
  qrcode: { width: 20, height: 20 },
  line: { width: 40, height: 0 },
  image: { width: 30, height: 30 },
  rect: { width: 40, height: 20 },
  staticTable: { width: 80, height: 20 },
  dynamicTable: { width: 120, height: 24 },
}

function nextId(elements: readonly PrintElementV2[]): string {
  const used = new Set(elements.map((element) => element.id))
  for (let n = elements.length + 1; ; n++) {
    if (!used.has(`e${n}`)) {
      return `e${n}`
    }
  }
}

const topZ = (elements: readonly PrintElementV2[]): number =>
  elements.reduce((max, element) => Math.max(max, element.z ?? 0), -1) + 1

/** 把矩形按左上角限制在区域内（尺寸大于区域时贴左上） */
export function clampRect(rect: Rect, area: Rect): Rect {
  const x = Math.min(Math.max(rect.x, area.x), Math.max(area.x + area.width - rect.width, area.x))
  const y = Math.min(Math.max(rect.y, area.y), Math.max(area.y + area.height - rect.height, area.y))
  return { ...rect, x: round(x), y: round(y) }
}

/** 在落点新建元素（落点是组件的左上角，没有落点则放在区域左上）；尺寸超出区域时缩小 */
export function createElement(
  type: ElementType,
  elements: readonly PrintElementV2[],
  area: Rect,
  at?: { x: number; y: number },
): PrintElementV2 {
  const size = DEFAULT_SIZES[type]
  const width = Math.min(size.width, area.width)
  const height = Math.min(size.height, area.height)
  const placed = clampRect(
    { x: at?.x ?? area.x, y: at?.y ?? area.y, width, height: type === 'line' ? 0 : height },
    area,
  )
  const base: PrintElementV2 = { id: nextId(elements), type, z: topZ(elements) }
  switch (type) {
    case 'line':
      return {
        ...base,
        x1: placed.x,
        y1: placed.y,
        x2: round(placed.x + width),
        y2: placed.y,
        borderWidth: 0.4,
        lineStyle: 'solid',
        color: '#000000',
      }
    case 'text':
      return { ...base, ...pos(placed), content: '', fontSize: 12 }
    case 'qrcode':
      return { ...base, ...pos(placed), content: '' }
    case 'image':
      return { ...base, ...pos(placed), source: 'upload', keepRatio: true, opacity: 100 }
    case 'rect':
      return { ...base, ...pos(placed), borderWidth: 0.5, lineStyle: 'solid', radius: 0 }
    case 'staticTable':
      return {
        ...base,
        ...pos(placed),
        ...tableGrid(2, 2, placed.width, placed.height),
        borderStyle: 'default',
        borderColor: '#333333',
      }
    case 'dynamicTable':
      return {
        ...base,
        ...pos(placed),
        dataSource: 'main',
        columns: [],
        showHeader: true,
        showIndex: false,
        autoRowHeight: false,
        rowHeight: 8,
        borderStyle: 'default',
        borderColor: '#333333',
      }
  }
}

const pos = (rect: Rect) => ({ x: rect.x, y: rect.y, width: rect.width, height: rect.height })

/** 静态表格的行高列宽：均分总高 / 总宽，并补齐单元格 */
export function tableGrid(
  rows: number,
  cols: number,
  width: number,
  height: number,
): Pick<PrintElementV2, 'rows' | 'cols' | 'rowHeights' | 'colWidths' | 'cells'> {
  return {
    rows,
    cols,
    rowHeights: Array.from({ length: rows }, () => round(height / rows)),
    colWidths: Array.from({ length: cols }, () => round(width / cols)),
    cells: Array.from({ length: rows }, () =>
      Array.from({ length: cols }, () => ({ content: '' })),
    ),
  }
}

// ───────────────────────── 移动、缩放 ─────────────────────────

/** 一个元素加上位移（线条四个端点一起移） */
function translate(element: PrintElementV2, dx: number, dy: number): PrintElementV2 {
  if (isLine(element)) {
    return {
      ...element,
      x1: round((element.x1 ?? 0) + dx),
      y1: round((element.y1 ?? 0) + dy),
      x2: round((element.x2 ?? 0) + dx),
      y2: round((element.y2 ?? 0) + dy),
    }
  }
  return { ...element, x: round((element.x ?? 0) + dx), y: round((element.y ?? 0) + dy) }
}

/** 元素的跟随者（直接跟随） */
export function followersOf(elements: readonly PrintElementV2[], id: string): string[] {
  return elements.filter((element) => element.followId === id).map((element) => element.id)
}

/**
 * 移动一组元素：整组作为一个整体限制在区域内；锁定的不动；被移动元素的跟随者一起移动（设计时联动，
 * 跟随者被单独选中并移动时，只移动它自己）。
 */
export function moveElements(
  elements: readonly PrintElementV2[],
  ids: readonly string[],
  dx: number,
  dy: number,
  area: Rect,
): PrintElementV2[] {
  const moving = new Set(ids.filter((id) => !isLocked(elements, id)))
  if (moving.size === 0) {
    return [...elements]
  }
  for (const id of [...moving]) {
    for (const follower of followersOf(elements, id)) {
      if (!isLocked(elements, follower)) {
        moving.add(follower)
      }
    }
  }
  const group = unionBounds(elements.filter((element) => moving.has(element.id)))
  if (!group) {
    return [...elements]
  }
  const clamped = clampRect({ ...group, x: group.x + dx, y: group.y + dy }, area)
  const ddx = clamped.x - group.x
  const ddy = clamped.y - group.y
  return elements.map((element) =>
    moving.has(element.id) ? translate(element, ddx, ddy) : element,
  )
}

const isLocked = (elements: readonly PrintElementV2[], id: string): boolean =>
  elements.find((element) => element.id === id)?.locked === true

export function unionBounds(elements: readonly PrintElementV2[]): Rect | null {
  if (elements.length === 0) {
    return null
  }
  let left = Infinity
  let top = Infinity
  let right = -Infinity
  let bottom = -Infinity
  for (const element of elements) {
    const rect = boundsOf(element)
    left = Math.min(left, rect.x)
    top = Math.min(top, rect.y)
    right = Math.max(right, rect.x + rect.width)
    bottom = Math.max(bottom, rect.y + rect.height)
  }
  return { x: left, y: top, width: right - left, height: bottom - top }
}

export type Handle = 'n' | 's' | 'e' | 'w' | 'ne' | 'nw' | 'se' | 'sw'

/** 拖手柄改变尺寸：不小于最小尺寸、不超出区域；锁定的不能缩放。返回新元素（线条请用 moveLineEnd） */
export function resizeElement(
  element: PrintElementV2,
  handle: Handle,
  dx: number,
  dy: number,
  area: Rect,
  keepRatio = false,
): PrintElementV2 {
  if (element.locked || isLine(element)) {
    return element
  }
  const start = boundsOf(element)
  let left = start.x
  let top = start.y
  let right = start.x + start.width
  let bottom = start.y + start.height
  if (handle.includes('w')) left += dx
  if (handle.includes('e')) right += dx
  if (handle.includes('n')) top += dy
  if (handle.includes('s')) bottom += dy

  left = Math.max(left, area.x)
  top = Math.max(top, area.y)
  right = Math.min(right, area.x + area.width)
  bottom = Math.min(bottom, area.y + area.height)
  if (right - left < MIN_SIZE) {
    if (handle.includes('w')) left = right - MIN_SIZE
    else right = left + MIN_SIZE
  }
  if (bottom - top < MIN_SIZE) {
    if (handle.includes('n')) top = bottom - MIN_SIZE
    else bottom = top + MIN_SIZE
  }
  if (keepRatio && start.width > 0 && start.height > 0 && handle.length === 2) {
    const ratio = start.width / start.height
    const width = right - left
    const height = bottom - top
    if (width / height > ratio) {
      const fitted = height * ratio
      if (handle.includes('w')) left = right - fitted
      else right = left + fitted
    } else {
      const fitted = width / ratio
      if (handle.includes('n')) top = bottom - fitted
      else bottom = top + fitted
    }
  }
  const next = {
    ...element,
    x: round(left),
    y: round(top),
    width: round(right - left),
    height: round(bottom - top),
  }
  return scaleTableTracks(next, start)
}

/** 表格整体缩放时，行高 / 列宽等比例跟着变 */
export function scaleTableTracks(next: PrintElementV2, from: Rect): PrintElementV2 {
  if (next.type !== 'staticTable') {
    return next
  }
  const fx = from.width > 0 ? (next.width ?? 0) / from.width : 1
  const fy = from.height > 0 ? (next.height ?? 0) / from.height : 1
  return {
    ...next,
    colWidths: next.colWidths?.map((value) => round(value * fx)),
    rowHeights: next.rowHeights?.map((value) => round(value * fy)),
  }
}

/** 拖线条端点（0 = 起点，1 = 终点），端点限制在区域内 */
export function moveLineEnd(
  element: PrintElementV2,
  end: 0 | 1,
  to: { x: number; y: number },
  area: Rect,
): PrintElementV2 {
  if (element.locked) {
    return element
  }
  const x = round(Math.min(Math.max(to.x, area.x), area.x + area.width))
  const y = round(Math.min(Math.max(to.y, area.y), area.y + area.height))
  return end === 0 ? { ...element, x1: x, y1: y } : { ...element, x2: x, y2: y }
}

// ───────────────────────── 吸附与参考线 ─────────────────────────

export interface Guide {
  axis: 'x' | 'y'
  /** 参考线位置（毫米） */
  at: number
}

/**
 * 拖动时的吸附：把移动中的矩形的左 / 中 / 右（上 / 中 / 下）与其他元素和区域的对应位置比较，
 * 在阈值内就吸附过去，并返回要画的参考线。返回的是需要再叠加的位移修正。
 */
export function snapMove(
  moving: Rect,
  others: readonly Rect[],
  area: Rect,
  threshold: number,
): { dx: number; dy: number; guides: Guide[] } {
  const xs = [moving.x, moving.x + moving.width / 2, moving.x + moving.width]
  const ys = [moving.y, moving.y + moving.height / 2, moving.y + moving.height]
  const targetX = [area.x, area.x + area.width / 2, area.x + area.width]
  const targetY = [area.y, area.y + area.height / 2, area.y + area.height]
  for (const rect of others) {
    targetX.push(rect.x, rect.x + rect.width / 2, rect.x + rect.width)
    targetY.push(rect.y, rect.y + rect.height / 2, rect.y + rect.height)
  }
  const bestX = nearest(xs, targetX, threshold)
  const bestY = nearest(ys, targetY, threshold)
  const guides: Guide[] = []
  if (bestX) guides.push({ axis: 'x', at: round(bestX.target) })
  if (bestY) guides.push({ axis: 'y', at: round(bestY.target) })
  return { dx: round(bestX?.delta ?? 0), dy: round(bestY?.delta ?? 0), guides }
}

function nearest(
  values: readonly number[],
  targets: readonly number[],
  threshold: number,
): { delta: number; target: number } | null {
  let best: { delta: number; target: number } | null = null
  for (const value of values) {
    for (const target of targets) {
      const delta = target - value
      if (Math.abs(delta) <= threshold && (!best || Math.abs(delta) < Math.abs(best.delta))) {
        best = { delta, target }
      }
    }
  }
  return best
}

// ───────────────────────── 对齐与分布 ─────────────────────────

export type AlignKind =
  'left' | 'hcenter' | 'right' | 'top' | 'vmiddle' | 'bottom' | 'hdistribute' | 'vdistribute'

/** 多选对齐 / 等距分布：以选中元素的整体范围为准；锁定的不动；至少 2 个（分布至少 3 个）才有效 */
export function alignElements(
  elements: readonly PrintElementV2[],
  ids: readonly string[],
  kind: AlignKind,
): PrintElementV2[] {
  const chosen = elements.filter((element) => ids.includes(element.id))
  const distribute = kind === 'hdistribute' || kind === 'vdistribute'
  if (chosen.length < (distribute ? 3 : 2)) {
    return [...elements]
  }
  const union = unionBounds(chosen)!
  const shifts = new Map<string, { dx: number; dy: number }>()

  if (distribute) {
    const horizontal = kind === 'hdistribute'
    const sorted = [...chosen].sort((a, b) =>
      horizontal ? boundsOf(a).x - boundsOf(b).x : boundsOf(a).y - boundsOf(b).y,
    )
    const total = sorted.reduce(
      (sum, element) => sum + (horizontal ? boundsOf(element).width : boundsOf(element).height),
      0,
    )
    const gap = ((horizontal ? union.width : union.height) - total) / (sorted.length - 1)
    let cursor = horizontal ? union.x : union.y
    for (const element of sorted) {
      const rect = boundsOf(element)
      const target = cursor
      shifts.set(
        element.id,
        horizontal ? { dx: target - rect.x, dy: 0 } : { dx: 0, dy: target - rect.y },
      )
      cursor += (horizontal ? rect.width : rect.height) + gap
    }
  } else {
    for (const element of chosen) {
      const rect = boundsOf(element)
      switch (kind) {
        case 'left':
          shifts.set(element.id, { dx: union.x - rect.x, dy: 0 })
          break
        case 'right':
          shifts.set(element.id, { dx: union.x + union.width - rect.width - rect.x, dy: 0 })
          break
        case 'hcenter':
          shifts.set(element.id, { dx: union.x + (union.width - rect.width) / 2 - rect.x, dy: 0 })
          break
        case 'top':
          shifts.set(element.id, { dx: 0, dy: union.y - rect.y })
          break
        case 'bottom':
          shifts.set(element.id, { dx: 0, dy: union.y + union.height - rect.height - rect.y })
          break
        case 'vmiddle':
          shifts.set(element.id, { dx: 0, dy: union.y + (union.height - rect.height) / 2 - rect.y })
          break
      }
    }
  }
  return elements.map((element) => {
    const shift = shifts.get(element.id)
    return shift && !element.locked ? translate(element, shift.dx, shift.dy) : element
  })
}

// ───────────────────────── 层级 ─────────────────────────

export type ZMove = 'up' | 'down' | 'top' | 'bottom'

/** 调整层级：按 z 排序后重排成 0..n-1（相邻交换 / 置顶 / 置底） */
export function reorderElement(
  elements: readonly PrintElementV2[],
  id: string,
  move: ZMove,
): PrintElementV2[] {
  const order = [...elements].sort(
    (a, b) => (a.z ?? 0) - (b.z ?? 0) || elements.indexOf(a) - elements.indexOf(b),
  )
  const index = order.findIndex((element) => element.id === id)
  if (index < 0) {
    return [...elements]
  }
  const [item] = order.splice(index, 1)
  const target =
    move === 'top'
      ? order.length
      : move === 'bottom'
        ? 0
        : move === 'up'
          ? Math.min(index + 1, order.length)
          : Math.max(index - 1, 0)
  order.splice(target, 0, item!)
  const z = new Map(order.map((element, position) => [element.id, position]))
  return elements.map((element) => ({ ...element, z: z.get(element.id) ?? 0 }))
}

// ───────────────────────── 位置跟随 ─────────────────────────

/** 可作为 `id` 的跟随目标的元素：类型合规、不是自己、不会形成环（目标自己不能直接或间接跟随 `id`） */
export function followTargets(elements: readonly PrintElementV2[], id: string): PrintElementV2[] {
  const self = elements.find((element) => element.id === id)
  if (!self || !FOLLOWER_TYPES.includes(self.type)) {
    return []
  }
  return elements.filter(
    (element) => element.id !== id && FOLLOW_TARGET_TYPES.includes(element.type),
  )
}

/** 设置跟随目标（空 = 取消）；目标不合规时原样返回 */
export function setFollow(
  elements: readonly PrintElementV2[],
  id: string,
  targetId: string | null,
): PrintElementV2[] {
  if (
    targetId !== null &&
    !followTargets(elements, id).some((element) => element.id === targetId)
  ) {
    return [...elements]
  }
  return elements.map((element) =>
    element.id === id ? { ...element, followId: targetId } : element,
  )
}

// ───────────────────────── 删除、复制粘贴 ─────────────────────────

/** 删除元素；跟随它们的元素自动关闭跟随 */
export function removeElements(
  elements: readonly PrintElementV2[],
  ids: readonly string[],
): PrintElementV2[] {
  const gone = new Set(ids)
  return elements
    .filter((element) => !gone.has(element.id))
    .map((element) =>
      element.followId && gone.has(element.followId) ? { ...element, followId: null } : element,
    )
}

/**
 * 粘贴：给副本新 ID，整体偏移（默认 5 mm）并限制在区域内；副本之间的跟随关系保留（指向副本），指向未复制元素的跟随关闭。
 * 受元素上限与「每模板一个动态列表」约束：超出的副本被丢弃。返回新的元素表与新增元素的 ID。
 */
export function pasteElements(
  elements: readonly PrintElementV2[],
  copied: readonly PrintElementV2[],
  area: Rect,
  offset = 5,
): { elements: PrintElementV2[]; added: string[] } {
  const result = [...elements]
  const idMap = new Map<string, string>()
  const accepted: PrintElementV2[] = []
  let dynamicCount = result.filter((element) => element.type === 'dynamicTable').length
  for (const source of copied) {
    if (result.length + accepted.length >= MAX_ELEMENTS) {
      break
    }
    if (source.type === 'dynamicTable') {
      if (dynamicCount >= MAX_DYNAMIC_TABLES) {
        continue
      }
      dynamicCount++
    }
    const id = nextId([...result, ...accepted])
    idMap.set(source.id, id)
    accepted.push({ ...(JSON.parse(JSON.stringify(source)) as PrintElementV2), id, locked: false })
  }
  const group = unionBounds(accepted)
  if (!group) {
    return { elements: result, added: [] }
  }
  const clamped = clampRect({ ...group, x: group.x + offset, y: group.y + offset }, area)
  const dx = clamped.x - group.x
  const dy = clamped.y - group.y
  const top = topZ(result)
  accepted.forEach((element, index) => {
    const moved = translate(element, dx, dy)
    result.push({
      ...moved,
      z: top + index,
      followId: element.followId ? (idMap.get(element.followId) ?? null) : null,
    })
  })
  return { elements: result, added: accepted.map((element) => element.id) }
}

/** 能否再添加该类型（元素上限；动态列表至多一个） */
export function canAdd(elements: readonly PrintElementV2[], type: ElementType): boolean {
  if (elements.length >= MAX_ELEMENTS) {
    return false
  }
  return type !== 'dynamicTable' || !elements.some((element) => element.type === 'dynamicTable')
}

// ───────────────────────── 框选与适配 ─────────────────────────

/** 框选：与选框相交的元素 ID */
export function elementsInRect(elements: readonly PrintElementV2[], box: Rect): string[] {
  return elements
    .filter((element) => {
      const rect = boundsOf(element)
      return (
        rect.x <= box.x + box.width &&
        rect.x + rect.width >= box.x &&
        rect.y <= box.y + box.height &&
        rect.y + rect.height >= box.y
      )
    })
    .map((element) => element.id)
}

/** 页眉 / 页脚高度变化后，把落到可放置区域之外的元素拉回区域内 */
export function fitToArea(elements: readonly PrintElementV2[], area: Rect): PrintElementV2[] {
  return elements.map((element) => {
    if (element.type === 'dynamicTable') {
      return element
    }
    const rect = boundsOf(element)
    const clamped = clampRect(rect, area)
    const dx = clamped.x - rect.x
    const dy = clamped.y - rect.y
    return dx === 0 && dy === 0 ? element : translate(element, dx, dy)
  })
}
