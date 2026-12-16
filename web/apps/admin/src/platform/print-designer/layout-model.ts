/**
 * 打印模板设计器（FE-301，F-K08）的版面模型：纸张 / 区域几何、元素的创建与移动缩放、提交前校验。
 * 版面结构、单位（毫米）与坐标系（原点在所属区域左上角）见后端 `PrintLayout`（ADR 0069 #4）；
 * 校验规则与后端 `PrintLayoutValidator` 一致，错误路径相同（`paper.widthMm`、`elements[2].width`），后端仍会再校验。
 */
import type { PrintElement, PrintLayout, PrintPaper, PrintTableColumn } from '@mes/api-client'
import type { FieldError, JsonValue } from '@mes/shared'

export const ELEMENT_TYPES = ['text', 'field', 'table', 'barcode', 'image', 'line'] as const
export type ElementType = (typeof ELEMENT_TYPES)[number]
export type Band = 'header' | 'body' | 'footer'
export const BANDS: readonly Band[] = ['header', 'body', 'footer']
export const PAPER_SIZES = ['A3', 'A4', 'A5', 'A6', 'custom'] as const
export const ALIGNS = ['left', 'center', 'right'] as const
export const BARCODE_FORMATS = ['qrcode', 'code128'] as const
export const LINE_SHAPES = ['horizontal', 'vertical', 'rect'] as const

/** 工具栏拖拽新元素时 dataTransfer 的类型 */
export const PALETTE_DRAG_TYPE = 'application/x-mes-print-element'

export const MAX_ELEMENTS = 200
export const MAX_COLUMNS = 20
export const MAX_TEXT_LENGTH = 500
export const MAX_LABEL_LENGTH = 50
export const MAX_IMAGE_BYTES = 200 * 1024
export const MAX_TOTAL_IMAGE_BYTES = 1024 * 1024
export const MIN_CUSTOM_MM = 20
export const MAX_CUSTOM_MM = 1000
export const MIN_ELEMENT_MM = 1
export const DEFAULT_MARGIN_MM = 10
export const DEFAULT_ROW_HEIGHT_MM = 7
export const MAX_TEMPLATE_NAME_LENGTH = 50

const STANDARD_SIZES: Record<string, [number, number]> = {
  A3: [297, 420],
  A4: [210, 297],
  A5: [148, 210],
  A6: [105, 148],
}
const IMAGE_PATTERN = /^data:image\/(png|jpeg);base64,([A-Za-z0-9+/]+={0,2})$/
const TOLERANCE = 0.01

/** 纸张换算后的尺寸（毫米） */
export interface PrintArea {
  pageWidth: number
  pageHeight: number
  margin: number
  headerHeight: number
  footerHeight: number
  contentWidth: number
  bodyHeight: number
}

export function printArea(paper: PrintPaper): PrintArea {
  const standard = STANDARD_SIZES[paper.size]
  let [pageWidth, pageHeight] = standard ?? [paper.widthMm ?? 0, paper.heightMm ?? 0]
  if (paper.orientation === 'landscape') {
    ;[pageWidth, pageHeight] = [pageHeight, pageWidth]
  }
  const margin = paper.marginMm ?? DEFAULT_MARGIN_MM
  const headerHeight = paper.headerHeightMm ?? 0
  const footerHeight = paper.footerHeightMm ?? 0
  return {
    pageWidth,
    pageHeight,
    margin,
    headerHeight,
    footerHeight,
    contentWidth: pageWidth - 2 * margin,
    bodyHeight: pageHeight - 2 * margin - headerHeight - footerHeight,
  }
}

export function bandHeight(area: PrintArea, band: string): number {
  if (band === 'header') {
    return area.headerHeight
  }
  return band === 'footer' ? area.footerHeight : area.bodyHeight
}

/** 新模板的起点：A4 纵向，只有正文 */
export function emptyLayout(): PrintLayout {
  return {
    paper: { size: 'A4', orientation: 'portrait', marginMm: DEFAULT_MARGIN_MM },
    elements: [],
  }
}

/** 新元素 ID：`e` + 递增序号，不与现有重复 */
export function nextElementId(elements: readonly PrintElement[]): string {
  const used = new Set(elements.map((element) => element.id))
  let n = elements.length + 1
  while (used.has(`e${n}`)) {
    n++
  }
  return `e${n}`
}

const round = (value: number): number => Math.round(value * 100) / 100

/** 元素的默认尺寸与属性；位置会被收敛进区域 */
export function createElement(
  type: ElementType,
  band: Band,
  elements: readonly PrintElement[],
  area: PrintArea,
  at: { x: number; y: number } = { x: 0, y: 0 },
): PrintElement {
  const base = { id: nextElementId(elements), type, band, x: at.x, y: at.y }
  let element: PrintElement
  switch (type) {
    case 'text':
      element = { ...base, width: 40, height: 6, text: '', fontSize: 10 }
      break
    case 'field':
      element = { ...base, width: 60, height: 6, fieldKey: '', label: '', fontSize: 10 }
      break
    case 'barcode':
      element = {
        ...base,
        width: 30,
        height: 30,
        text: '',
        barcodeFormat: 'qrcode',
        showText: false,
      }
      break
    case 'image':
      element = { ...base, width: 30, height: 15, imageData: '' }
      break
    case 'line':
      element = { ...base, width: 60, height: 0.5, shape: 'horizontal' }
      break
    case 'table':
      element = {
        ...base,
        band: 'body',
        width: area.contentWidth,
        detailKey: '',
        columns: [],
        rowHeight: DEFAULT_ROW_HEIGHT_MM,
        fontSize: 10,
      }
      break
  }
  return fitElement(element, area)
}

/** 把元素收敛进所属区域：宽不超出内容区、起点与高度不越过区域底边（表格高度不限） */
export function fitElement(element: PrintElement, area: PrintArea): PrintElement {
  const height = bandHeight(area, element.band)
  const width = Math.min(Math.max(element.width, MIN_ELEMENT_MM), area.contentWidth)
  const x = Math.min(Math.max(element.x, 0), area.contentWidth - width)
  const unbounded = element.type === 'table'
  let elementHeight = element.height ?? null
  if (elementHeight !== null && !unbounded) {
    elementHeight = Math.min(Math.max(elementHeight, 0.1), Math.max(height, 0.1))
  }
  const maxY = Math.max(height - (unbounded ? 0 : (elementHeight ?? 0)), 0)
  const y = Math.min(Math.max(element.y, 0), maxY)
  return {
    ...element,
    x: round(x),
    y: round(y),
    width: round(width),
    height: elementHeight === null ? null : round(elementHeight),
  }
}

/** 纸张、页眉页脚高度改变后，所有元素重新收敛；区域没有了的元素挪到正文 */
export function refitLayout(layout: PrintLayout): PrintLayout {
  const area = printArea(layout.paper)
  return {
    ...layout,
    elements: layout.elements.map((element) => {
      const band = bandHeight(area, element.band) > 0 ? element.band : 'body'
      return fitElement({ ...element, band }, area)
    }),
  }
}

/** 元素在画布上显示的高度（未给高度的文字按字号估算，表格按三行示意） */
export function displayHeight(element: PrintElement): number {
  if (element.type === 'table') {
    return element.height ?? (element.rowHeight ?? DEFAULT_ROW_HEIGHT_MM) * 3
  }
  return element.height ?? round((element.fontSize ?? 10) * 0.45)
}

export function moveElement(
  element: PrintElement,
  dx: number,
  dy: number,
  area: PrintArea,
): PrintElement {
  return fitElement({ ...element, x: element.x + dx, y: element.y + dy }, area)
}

export function resizeElement(
  element: PrintElement,
  dw: number,
  dh: number,
  area: PrintArea,
): PrintElement {
  return fitElement(
    {
      ...element,
      width: element.width + dw,
      height: round(displayHeight(element) + dh),
    },
    area,
  )
}

/** 明细表的列：按字段清单生成默认列（表头取字段名） */
export function columnsFor(fields: readonly { key: string; label: string }[]): PrintTableColumn[] {
  return fields.slice(0, MAX_COLUMNS).map((field) => ({ title: field.label, fieldKey: field.key }))
}

/** 在文本末尾插入 `{{字段键}}` 占位符 */
export function appendPlaceholder(text: string | null | undefined, key: string): string {
  return `${text ?? ''}{{${key}}}`
}

/** `data:` URI 的解码字节数；格式不对返回 `null` */
export function imageBytes(data: string | null | undefined): number | null {
  const match = data ? IMAGE_PATTERN.exec(data) : null
  const base64 = match?.[2]
  if (!base64) {
    return null
  }
  const padding = base64.endsWith('==') ? 2 : base64.endsWith('=') ? 1 : 0
  return Math.floor((base64.length * 3) / 4) - padding
}

function error(field: string, key: string, args?: Record<string, JsonValue>): FieldError {
  return { field, code: key, messageKey: key, ...(args ? { args } : {}) }
}

const required = (field: string): FieldError => error(field, 'validation.required')

/** 与后端一致的版面检查；`detailKeys` 是对象声明的明细表键 */
export function validateLayout(
  layout: PrintLayout,
  detailKeys: readonly string[] = [],
): FieldError[] {
  const errors: FieldError[] = []
  const { paper } = layout
  if (!(PAPER_SIZES as readonly string[]).includes(paper.size)) {
    return [error('paper.size', 'validation.option_invalid')]
  }
  if (paper.size === 'custom') {
    checkRange(errors, 'paper.widthMm', paper.widthMm, MIN_CUSTOM_MM, MAX_CUSTOM_MM, true)
    checkRange(errors, 'paper.heightMm', paper.heightMm, MIN_CUSTOM_MM, MAX_CUSTOM_MM, true)
  }
  checkRange(errors, 'paper.marginMm', paper.marginMm, 0, 50, false)
  checkRange(errors, 'paper.headerHeightMm', paper.headerHeightMm, 0, 200, false)
  checkRange(errors, 'paper.footerHeightMm', paper.footerHeightMm, 0, 200, false)
  if (errors.length > 0) {
    return errors
  }
  const area = printArea(paper)
  if (area.contentWidth < 10 || area.bodyHeight < 10) {
    return [error('paper.marginMm', 'validation.max', { max: 0 })]
  }
  if (layout.elements.length > MAX_ELEMENTS) {
    return [error('elements', 'validation.max_rows', { max: MAX_ELEMENTS })]
  }

  const ids = new Set<string>()
  let tables = 0
  let images = 0
  layout.elements.forEach((element, index) => {
    const path = `elements[${index}]`
    if (!element.id || element.id.length > 40) {
      errors.push(required(`${path}.id`))
    } else if (ids.has(element.id)) {
      errors.push(error(`${path}.id`, 'validation.duplicated'))
    }
    ids.add(element.id)
    checkPlacement(errors, path, element, area)
    if (element.fontSize !== null && element.fontSize !== undefined) {
      checkRange(errors, `${path}.fontSize`, element.fontSize, 4, 72, false)
    }
    switch (element.type) {
      case 'text':
        checkText(errors, `${path}.text`, element.text)
        break
      case 'field':
        if (!element.fieldKey?.trim()) {
          errors.push(required(`${path}.fieldKey`))
        }
        if ((element.label ?? '').length > MAX_LABEL_LENGTH) {
          errors.push(error(`${path}.label`, 'validation.max_length', { max: MAX_LABEL_LENGTH }))
        }
        break
      case 'barcode':
        if (!(BARCODE_FORMATS as readonly string[]).includes(element.barcodeFormat ?? '')) {
          errors.push(error(`${path}.barcodeFormat`, 'validation.option_invalid'))
        }
        checkText(errors, `${path}.text`, element.text)
        break
      case 'image': {
        const bytes = imageBytes(element.imageData)
        if (bytes === null) {
          errors.push(required(`${path}.imageData`))
        } else if (bytes > MAX_IMAGE_BYTES) {
          errors.push(error(`${path}.imageData`, 'validation.max', { max: '200 KB' }))
        } else {
          images += bytes
        }
        break
      }
      case 'table':
        tables++
        checkTable(errors, path, element, detailKeys)
        break
    }
  })
  if (tables > 1) {
    errors.push(error('elements', 'validation.max', { max: 1 }))
  }
  if (images > MAX_TOTAL_IMAGE_BYTES) {
    errors.push(error('elements', 'validation.max', { max: '1024 KB' }))
  }
  return errors
}

function checkRange(
  errors: FieldError[],
  field: string,
  value: number | null | undefined,
  min: number,
  max: number,
  isRequired: boolean,
): void {
  if (value === null || value === undefined || Number.isNaN(value)) {
    if (isRequired) {
      errors.push(required(field))
    }
    return
  }
  if (value < min) {
    errors.push(error(field, 'validation.min', { min }))
  } else if (value > max) {
    errors.push(error(field, 'validation.max', { max }))
  }
}

function checkText(errors: FieldError[], field: string, text: string | null | undefined): void {
  if (!text?.trim()) {
    errors.push(required(field))
  } else if (text.length > MAX_TEXT_LENGTH) {
    errors.push(error(field, 'validation.max_length', { max: MAX_TEXT_LENGTH }))
  }
}

function checkPlacement(
  errors: FieldError[],
  path: string,
  element: PrintElement,
  area: PrintArea,
): void {
  if (!(BANDS as readonly string[]).includes(element.band)) {
    errors.push(error(`${path}.band`, 'validation.option_invalid'))
    return
  }
  const height = bandHeight(area, element.band)
  if (
    (element.band !== 'body' && height <= 0) ||
    (element.type === 'table' && element.band !== 'body')
  ) {
    errors.push(error(`${path}.band`, 'validation.option_invalid'))
    return
  }
  const unbounded = element.type === 'table'
  const before = errors.length
  checkRange(errors, `${path}.x`, element.x, 0, area.contentWidth, true)
  checkRange(errors, `${path}.y`, element.y, 0, height, true)
  checkRange(errors, `${path}.width`, element.width, 1, area.contentWidth, true)
  if (errors.length === before && element.x + element.width > area.contentWidth + TOLERANCE) {
    errors.push(
      error(`${path}.width`, 'validation.max', { max: round(area.contentWidth - element.x) }),
    )
  }
  if (element.height !== null && element.height !== undefined) {
    const heightBefore = errors.length
    checkRange(errors, `${path}.height`, element.height, 0.1, unbounded ? 10000 : height, true)
    if (
      !unbounded &&
      errors.length === heightBefore &&
      element.y + element.height > height + TOLERANCE
    ) {
      errors.push(error(`${path}.height`, 'validation.max', { max: round(height - element.y) }))
    }
  } else if (element.type === 'barcode' || element.type === 'image') {
    errors.push(required(`${path}.height`))
  }
}

function checkTable(
  errors: FieldError[],
  path: string,
  element: PrintElement,
  detailKeys: readonly string[],
): void {
  if (!element.detailKey?.trim()) {
    errors.push(required(`${path}.detailKey`))
  } else if (!detailKeys.includes(element.detailKey)) {
    errors.push(error(`${path}.detailKey`, 'validation.option_invalid'))
  }
  checkRange(errors, `${path}.rowHeight`, element.rowHeight, 3, 50, false)
  const columns = element.columns ?? []
  if (columns.length === 0) {
    errors.push(error(`${path}.columns`, 'validation.min_rows', { min: 1 }))
    return
  }
  if (columns.length > MAX_COLUMNS) {
    errors.push(error(`${path}.columns`, 'validation.max_rows', { max: MAX_COLUMNS }))
    return
  }
  let fixed = 0
  let flexible = 0
  let columnErrors = 0
  columns.forEach((column, index) => {
    const cpath = `${path}.columns[${index}]`
    if (!column.title.trim()) {
      errors.push(required(`${cpath}.title`))
      columnErrors++
    }
    if (!column.fieldKey.trim()) {
      errors.push(required(`${cpath}.fieldKey`))
      columnErrors++
    }
    if (column.width === null || column.width === undefined) {
      flexible++
    } else {
      const before = errors.length
      checkRange(errors, `${cpath}.width`, column.width, 1, element.width, false)
      columnErrors += errors.length - before
      fixed += column.width
    }
  })
  if (
    columnErrors === 0 &&
    (fixed > element.width + TOLERANCE || (flexible > 0 && element.width - fixed < flexible))
  ) {
    errors.push(error(`${path}.columns`, 'validation.max', { max: round(element.width) }))
  }
}
