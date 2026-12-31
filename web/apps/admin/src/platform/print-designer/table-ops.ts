// 两种表格组件的编辑操作（FE-322，纯函数）：静态表格改行列数 / 改单元格，动态列表加删列。
import type { PrintCell, PrintColumn, PrintElementV2 } from '@mes/api-client'

const round = (value: number): number => Math.round(value * 100) / 100
const sum = (values: readonly number[]): number => values.reduce((total, value) => total + value, 0)

/** 后端对行数、列数的上限（见 `PrintLayoutV2Validator`） */
export const MAX_TABLE_ROWS = 50
export const MAX_COLUMNS = 20

/** 把一组尺寸按比例缩放到给定总和，最后一项吸收取整误差 */
function scaleTo(sizes: readonly number[], total: number): number[] {
  const current = sum(sizes)
  if (sizes.length === 0 || current <= 0) {
    return [...sizes]
  }
  const scaled = sizes.map((size) => round((size * total) / current))
  scaled[scaled.length - 1] = round(total - sum(scaled.slice(0, -1)))
  return scaled
}

/** 调整后的尺寸：保留已有的，新增的取平均，再缩放回原总尺寸（元素宽高不变） */
function resizeSizes(old: readonly number[], count: number, total: number): number[] {
  const average = old.length > 0 ? sum(old) / old.length : total / count
  const next = Array.from({ length: count }, (_, index) => old[index] ?? average)
  return scaleTo(next, total)
}

/** 静态表格改行列数：保留左上角已有的单元格与比例，总宽高不变 */
export function resizeGrid(
  element: PrintElementV2,
  rows: number,
  cols: number,
): Pick<PrintElementV2, 'rows' | 'cols' | 'rowHeights' | 'colWidths' | 'cells'> {
  const oldCells = element.cells ?? []
  return {
    rows,
    cols,
    rowHeights: resizeSizes(element.rowHeights ?? [], rows, element.height ?? 0),
    colWidths: resizeSizes(element.colWidths ?? [], cols, element.width ?? 0),
    cells: Array.from({ length: rows }, (_, r) =>
      Array.from({ length: cols }, (_, c) => oldCells[r]?.[c] ?? { content: '' }),
    ),
  }
}

/** 改小行列数会丢掉的单元格里是否有内容（有则需要二次确认） */
export function losesContent(element: PrintElementV2, rows: number, cols: number): boolean {
  return (element.cells ?? []).some((line, r) =>
    line.some((cell, c) => (r >= rows || c >= cols) && (cell.content ?? '') !== ''),
  )
}

/** 改一个单元格的属性 */
export function patchCell(
  element: PrintElementV2,
  row: number,
  col: number,
  changes: Partial<PrintCell>,
): PrintCell[][] {
  return (element.cells ?? []).map((line, r) =>
    r === row ? line.map((cell, c) => (c === col ? { ...cell, ...changes } : cell)) : line,
  )
}

/** 新列：列名由调用处按多语言生成 */
export const newColumn = (title: string): PrintColumn => ({ title, content: '', format: 'default' })

/** 改列数：加列用 `titleOf(序号)` 起名；减列从末尾删 */
export function resizeColumns(
  columns: readonly PrintColumn[],
  count: number,
  titleOf: (index: number) => string,
): PrintColumn[] {
  return Array.from(
    { length: count },
    (_, index) => columns[index] ?? newColumn(titleOf(index + 1)),
  )
}

/** 删除一列（至少留一列由调用处保证） */
export const removeColumn = (columns: readonly PrintColumn[], index: number): PrintColumn[] =>
  columns.filter((_, position) => position !== index)

/** 改某一列的属性 */
export function patchColumn(
  columns: readonly PrintColumn[],
  index: number,
  changes: Partial<PrintColumn>,
): PrintColumn[] {
  return columns.map((column, position) =>
    position === index ? { ...column, ...changes } : column,
  )
}
