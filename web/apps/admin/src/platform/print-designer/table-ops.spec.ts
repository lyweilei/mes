import type { PrintElementV2 } from '@mes/api-client'
import { describe, expect, it } from 'vitest'

import { tableGrid } from './layout-ops'
import {
  losesContent,
  patchCell,
  patchColumn,
  removeColumn,
  resizeColumns,
  resizeGrid,
} from './table-ops'

const table = (): PrintElementV2 => ({
  id: 'e1',
  type: 'staticTable',
  x: 0,
  y: 0,
  width: 80,
  height: 20,
  ...tableGrid(2, 2, 80, 20),
})

describe('table-ops', () => {
  it('加行列：保留已有单元格，总宽高不变', () => {
    const element = table()
    element.cells![0]![0] = { content: 'A' }
    const next = resizeGrid(element, 3, 4)
    expect(next.cells![0]![0]?.content).toBe('A')
    expect(next.cells).toHaveLength(3)
    expect(next.cells![2]).toHaveLength(4)
    expect(next.rowHeights!.reduce((a, b) => a + b, 0)).toBeCloseTo(20, 2)
    expect(next.colWidths!.reduce((a, b) => a + b, 0)).toBeCloseTo(80, 2)
    expect(next.colWidths).toHaveLength(4)
  })

  it('减行列：丢掉末尾；丢掉的格里有内容才需要确认', () => {
    const element = table()
    expect(losesContent(element, 1, 1)).toBe(false)
    element.cells![1]![1] = { content: 'X' }
    expect(losesContent(element, 1, 1)).toBe(true)
    expect(losesContent(element, 2, 2)).toBe(false)
    expect(resizeGrid(element, 1, 1).cells).toEqual([[{ content: '' }]])
  })

  it('改一个单元格不动别的', () => {
    const next = patchCell(table(), 1, 0, { align: 'right' })
    expect(next[1]![0]).toMatchObject({ align: 'right' })
    expect(next[0]![0]).toEqual({ content: '' })
  })

  it('动态列表加删改列', () => {
    const columns = resizeColumns([], 3, (n) => `列${n}`)
    expect(columns.map((column) => column.title)).toEqual(['列1', '列2', '列3'])
    expect(resizeColumns(columns, 2, (n) => `列${n}`)).toHaveLength(2)
    expect(resizeColumns(columns, 4, (n) => `列${n}`)[3]?.title).toBe('列4')
    expect(removeColumn(columns, 1).map((column) => column.title)).toEqual(['列1', '列3'])
    expect(patchColumn(columns, 0, { content: '{{qty}}' })[0]?.content).toBe('{{qty}}')
  })
})
