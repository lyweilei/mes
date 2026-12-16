import type { PrintElement, PrintLayout } from '@mes/api-client'
import { describe, expect, it } from 'vitest'

import {
  appendPlaceholder,
  columnsFor,
  createElement,
  emptyLayout,
  fitElement,
  imageBytes,
  moveElement,
  nextElementId,
  printArea,
  refitLayout,
  resizeElement,
  validateLayout,
} from './layout-model'

const PNG =
  'data:image/png;base64,iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mNkYPhfDwAChwGA60e6kgAAAABJRU5ErkJggg=='

function layoutWith(...elements: PrintElement[]): PrintLayout {
  return { ...emptyLayout(), elements }
}
const text = (patch: Partial<PrintElement> = {}): PrintElement => ({
  id: 'e1',
  type: 'text',
  band: 'body',
  x: 0,
  y: 0,
  width: 40,
  height: 6,
  text: 'hi',
  ...patch,
})
const paths = (layout: PrintLayout, details: string[] = []) =>
  validateLayout(layout, details).map((item) => item.field)

describe('printArea', () => {
  it('A4 纵向去掉页边距、页眉页脚', () => {
    const area = printArea({ size: 'A4', marginMm: 10, headerHeightMm: 20, footerHeightMm: 15 })
    expect(area.contentWidth).toBe(190)
    expect(area.bodyHeight).toBe(297 - 20 - 20 - 15)
  })

  it('横向交换宽高；自定义纸张用给定宽高；页边距缺省为 10', () => {
    expect(printArea({ size: 'A4', orientation: 'landscape' }).pageWidth).toBe(297)
    const label = printArea({ size: 'custom', widthMm: 60, heightMm: 40, marginMm: 0 })
    expect([label.contentWidth, label.bodyHeight]).toEqual([60, 40])
    expect(printArea({ size: 'A5' }).margin).toBe(10)
  })
})

describe('元素创建与几何', () => {
  const area = printArea(emptyLayout().paper)

  it('新元素 ID 不与现有重复', () => {
    expect(nextElementId([])).toBe('e1')
    expect(nextElementId([text({ id: 'e2' })])).toBe('e3')
    expect(nextElementId([text({ id: 'e2' }), text({ id: 'e3' })])).toBe('e4')
  })

  it('表格只能在正文、宽度铺满内容区；放不下的位置被收敛', () => {
    const table = createElement('table', 'footer', [], area)
    expect(table.band).toBe('body')
    expect(table.width).toBe(area.contentWidth)
    const barcode = createElement('barcode', 'body', [], area, { x: 9999, y: 9999 })
    expect(barcode.x + barcode.width).toBeLessThanOrEqual(area.contentWidth)
    expect(barcode.y + (barcode.height ?? 0)).toBeLessThanOrEqual(area.bodyHeight)
  })

  it('移动与缩放不会越出区域，宽度至少 1 毫米', () => {
    const moved = moveElement(text({ x: 5 }), -100, 0, area)
    expect(moved.x).toBe(0)
    const shrunk = resizeElement(text(), -100, -100, area)
    expect(shrunk.width).toBe(1)
    expect(shrunk.height).toBe(0.1)
    expect(fitElement(text({ width: 9999 }), area).width).toBe(area.contentWidth)
  })

  it('页眉高度改为 0 后，页眉元素挪到正文', () => {
    const layout: PrintLayout = {
      paper: { size: 'A4', headerHeightMm: 0 },
      elements: [text({ band: 'header' })],
    }
    expect(refitLayout(layout).elements[0]?.band).toBe('body')
  })
})

describe('辅助', () => {
  it('占位符追加到末尾；按字段生成列', () => {
    expect(appendPlaceholder('编码：', 'code')).toBe('编码：{{code}}')
    expect(appendPlaceholder(null, 'page')).toBe('{{page}}')
    expect(columnsFor([{ key: 'qty', label: '数量' }])).toEqual([
      { title: '数量', fieldKey: 'qty' },
    ])
  })

  it('图片字节数按 base64 解码计，格式不对为 null', () => {
    expect(imageBytes(PNG)).toBe(70)
    expect(imageBytes('data:image/gif;base64,AAAA')).toBeNull()
    expect(imageBytes('')).toBeNull()
  })
})

describe('validateLayout', () => {
  it('空版面与合法元素通过', () => {
    expect(validateLayout(emptyLayout())).toEqual([])
    expect(validateLayout(layoutWith(text()))).toEqual([])
  })

  it('自定义纸张必须给宽高且在范围内', () => {
    expect(paths({ paper: { size: 'custom' }, elements: [] })).toEqual([
      'paper.widthMm',
      'paper.heightMm',
    ])
    expect(paths({ paper: { size: 'custom', widthMm: 5, heightMm: 40 }, elements: [] })).toEqual([
      'paper.widthMm',
    ])
  })

  it('元素错误带后端同样的路径', () => {
    const layout = layoutWith(
      text({ id: 'a', text: '' }),
      text({ id: 'a', width: 500 }),
      { id: 'c', type: 'field', band: 'body', x: 0, y: 0, width: 20, fieldKey: '' },
      {
        id: 'd',
        type: 'barcode',
        band: 'body',
        x: 0,
        y: 0,
        width: 20,
        barcodeFormat: 'qrcode',
        text: 'x',
      },
    )
    expect(paths(layout)).toEqual([
      'elements[0].text',
      'elements[1].id',
      'elements[1].width',
      'elements[2].fieldKey',
      'elements[3].height',
    ])
  })

  it('没有页眉高度时不能把元素放在页眉；元素不能越出区域', () => {
    expect(paths(layoutWith(text({ band: 'header' })))).toEqual(['elements[0].band'])
    expect(paths(layoutWith(text({ x: 180 })))).toEqual(['elements[0].width'])
    expect(paths(layoutWith(text({ y: 270, height: 20 })))).toEqual(['elements[0].height'])
  })

  it('图片必须是 png / jpeg 的 data URI', () => {
    const image = (imageData: string): PrintElement => ({
      id: 'i',
      type: 'image',
      band: 'body',
      x: 0,
      y: 0,
      width: 10,
      height: 10,
      imageData,
    })
    expect(validateLayout(layoutWith(image(PNG)))).toEqual([])
    expect(paths(layoutWith(image('')))).toEqual(['elements[0].imageData'])
  })

  it('明细表：明细表键必须是对象声明的、至少一列、固定列宽不超过表宽、至多一个表', () => {
    const table = (patch: Partial<PrintElement> = {}): PrintElement => ({
      id: 't1',
      type: 'table',
      band: 'body',
      x: 0,
      y: 0,
      width: 100,
      detailKey: 'lines',
      columns: [
        { title: '数量', fieldKey: 'qty', width: 60 },
        { title: '名称', fieldKey: 'name' },
      ],
      ...patch,
    })
    expect(validateLayout(layoutWith(table()), ['lines'])).toEqual([])
    expect(paths(layoutWith(table()), ['other'])).toEqual(['elements[0].detailKey'])
    expect(paths(layoutWith(table({ columns: [] })), ['lines'])).toEqual(['elements[0].columns'])
    expect(
      paths(
        layoutWith(
          table({
            columns: [
              { title: 'a', fieldKey: 'a', width: 100 },
              { title: 'b', fieldKey: 'b' },
            ],
          }),
        ),
        ['lines'],
      ),
    ).toEqual(['elements[0].columns'])
    expect(paths(layoutWith(table(), table({ id: 't2' })), ['lines'])).toEqual(['elements'])
    expect(
      paths(layoutWith(table({ columns: [{ title: '', fieldKey: 'a' }] })), ['lines']),
    ).toEqual(['elements[0].columns[0].title'])
  })
})
