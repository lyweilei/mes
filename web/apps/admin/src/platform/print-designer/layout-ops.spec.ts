import type { PrintElementV2, PrintLayoutV2 } from '@mes/api-client'
import { describe, expect, it } from 'vitest'

import { createHistory } from './history'
import {
  alignElements,
  applyOrientation,
  applyPaperSize,
  boundsOf,
  canAdd,
  createElement,
  elementsInRect,
  emptyLayoutV2,
  followTargets,
  moveElements,
  moveLineEnd,
  pasteElements,
  removeElements,
  reorderElement,
  resizeElement,
  setFollow,
  snapMove,
  usableArea,
  type Rect,
} from './layout-ops'

const area: Rect = { x: 10, y: 10, width: 190, height: 277 }

const text = (
  id: string,
  x: number,
  y: number,
  width = 20,
  height = 10,
  extra: Partial<PrintElementV2> = {},
): PrintElementV2 => ({
  id,
  type: 'text',
  x,
  y,
  width,
  height,
  z: 0,
  ...extra,
})

describe('纸张', () => {
  it('选预设尺寸按方向取宽高，自定义保留原宽高', () => {
    const paper = emptyLayoutV2().paper
    expect(applyPaperSize(paper, '60x40')).toMatchObject({ widthMm: 60, heightMm: 40 })
    expect(applyPaperSize(paper, '60x40', 'landscape')).toMatchObject({ widthMm: 40, heightMm: 60 })
    expect(applyPaperSize({ ...paper, widthMm: 123, heightMm: 77 }, 'custom')).toMatchObject({
      widthMm: 123,
      heightMm: 77,
    })
  })

  it('切换方向互换宽高', () => {
    const paper = applyOrientation(emptyLayoutV2().paper, 'landscape')
    expect([paper.widthMm, paper.heightMm]).toEqual([297, 210])
    expect(applyOrientation(paper, 'landscape')).toBe(paper)
  })

  it('可放置区域扣除页边距与页眉页脚', () => {
    const layout: PrintLayoutV2 = {
      ...emptyLayoutV2(),
      header: { heightMm: 15 },
      footer: { heightMm: 10 },
    }
    expect(usableArea(layout)).toEqual({ x: 10, y: 25, width: 190, height: 252 })
  })
})

describe('新建元素', () => {
  it('落点限制在区域内并分配不重复的 ID 与最高层级', () => {
    const first = createElement('text', [], area, { x: 500, y: 500 })
    expect(first.x! + first.width!).toBeLessThanOrEqual(200)
    expect(first.y! + first.height!).toBeLessThanOrEqual(287)
    const second = createElement('rect', [first], area)
    expect(second.id).not.toBe(first.id)
    expect(second.z).toBeGreaterThan(first.z!)
  })

  it('线条有两端点，高度为零', () => {
    const line = createElement('line', [], area, { x: 20, y: 30 })
    expect(boundsOf(line)).toEqual({ x: 20, y: 30, width: 40, height: 0 })
  })

  it('动态列表至多一个，元素数有上限', () => {
    const table = createElement('dynamicTable', [], area)
    expect(canAdd([table], 'dynamicTable')).toBe(false)
    expect(canAdd([table], 'text')).toBe(true)
    expect(
      canAdd(
        Array.from({ length: 200 }, (_, i) => text(`e${i}`, 10, 10)),
        'text',
      ),
    ).toBe(false)
  })

  it('静态表格默认 2×2 并均分宽高', () => {
    const table = createElement('staticTable', [], area)
    expect(table.rows).toBe(2)
    expect(table.cols).toBe(2)
    expect(table.cells).toHaveLength(2)
    expect(table.colWidths!.reduce((a, b) => a + b, 0)).toBeCloseTo(table.width!, 1)
  })
})

describe('移动与缩放', () => {
  it('整组作为整体限制在区域内', () => {
    const elements = [text('a', 10, 10), text('b', 100, 10)]
    const moved = moveElements(elements, ['a', 'b'], -50, 5, area)
    expect(moved[0]!.x).toBe(10)
    expect(moved[1]!.x).toBe(100) // 整组被左边的 a 挡住，一起不动
    expect(moved[0]!.y).toBe(15)
  })

  it('锁定的元素不动', () => {
    const moved = moveElements([text('a', 20, 20, 20, 10, { locked: true })], ['a'], 10, 10, area)
    expect(moved[0]!.x).toBe(20)
  })

  it('线条四个端点一起移动', () => {
    const line: PrintElementV2 = { id: 'l', type: 'line', x1: 20, y1: 20, x2: 60, y2: 40 }
    const [moved] = moveElements([line], ['l'], 5, 5, area)
    expect([moved!.x1, moved!.y1, moved!.x2, moved!.y2]).toEqual([25, 25, 65, 45])
  })

  it('目标移动时跟随者一起移动，跟随者单独移动不影响目标', () => {
    const qr: PrintElementV2 = {
      id: 'q',
      type: 'qrcode',
      x: 50,
      y: 50,
      width: 20,
      height: 20,
      followId: 'a',
    }
    const elements = [text('a', 20, 20), qr]
    const byTarget = moveElements(elements, ['a'], 10, 0, area)
    expect(byTarget[1]!.x).toBe(60)
    const byFollower = moveElements(elements, ['q'], 10, 0, area)
    expect(byFollower[0]!.x).toBe(20)
    expect(byFollower[1]!.x).toBe(60)
  })

  it('缩放不小于最小尺寸、不超出区域，锁定的不能缩放', () => {
    const element = text('a', 20, 20, 40, 20)
    expect(resizeElement(element, 'se', -100, -100, area)).toMatchObject({ width: 2, height: 2 })
    expect(resizeElement(element, 'se', 1000, 1000, area)).toMatchObject({
      width: 180,
      height: 267,
    })
    expect(resizeElement(element, 'nw', -100, -100, area)).toMatchObject({ x: 10, y: 10 })
    expect(resizeElement({ ...element, locked: true }, 'se', 10, 10, area).width).toBe(40)
  })

  it('保持比例缩放', () => {
    const element = text('a', 20, 20, 40, 20)
    const resized = resizeElement(element, 'se', 20, 0, area, true)
    expect(resized.width! / resized.height!).toBeCloseTo(2, 1)
  })

  it('表格整体缩放时行高列宽等比例', () => {
    const table = createElement('staticTable', [], area, { x: 20, y: 20 })
    const bigger = resizeElement(table, 'se', table.width!, 0, area)
    expect(bigger.colWidths![0]).toBeCloseTo(table.colWidths![0]! * 2, 1)
    expect(bigger.rowHeights).toEqual(table.rowHeights)
  })

  it('拖线条端点', () => {
    const line: PrintElementV2 = { id: 'l', type: 'line', x1: 20, y1: 20, x2: 60, y2: 20 }
    expect(moveLineEnd(line, 1, { x: 999, y: 30 }, area)).toMatchObject({ x2: 200, y2: 30 })
  })
})

describe('吸附', () => {
  it('在阈值内吸附到其他元素的边与中线并给出参考线', () => {
    const others: Rect[] = [{ x: 100, y: 100, width: 30, height: 20 }]
    const result = snapMove({ x: 98.5, y: 60, width: 20, height: 10 }, others, area, 2)
    expect(result.dx).toBeCloseTo(1.5)
    expect(result.guides).toContainEqual({ axis: 'x', at: 100 })
  })

  it('阈值外不吸附', () => {
    const result = snapMove(
      { x: 50, y: 50, width: 20, height: 10 },
      [],
      { x: 0, y: 0, width: 300, height: 300 },
      1,
    )
    expect(result).toEqual({ dx: 0, dy: 0, guides: [] })
  })

  it('也吸附到区域边缘', () => {
    const result = snapMove({ x: 10.8, y: 40, width: 20, height: 10 }, [], area, 2)
    expect(result.dx).toBeCloseTo(-0.8)
  })
})

describe('对齐与分布', () => {
  const elements = [
    text('a', 20, 20, 10, 10),
    text('b', 60, 50, 20, 10),
    text('c', 100, 80, 10, 10),
  ]

  it('左对齐 / 右对齐 / 水平居中', () => {
    expect(alignElements(elements, ['a', 'b', 'c'], 'left').map((e) => e.x)).toEqual([20, 20, 20])
    expect(alignElements(elements, ['a', 'b', 'c'], 'right').map((e) => e.x! + e.width!)).toEqual([
      110, 110, 110,
    ])
    const centered = alignElements(elements, ['a', 'b', 'c'], 'hcenter')
    expect(centered.map((e) => e.x! + e.width! / 2)).toEqual([65, 65, 65])
  })

  it('垂直方向对齐', () => {
    expect(alignElements(elements, ['a', 'b', 'c'], 'top').map((e) => e.y)).toEqual([20, 20, 20])
    expect(alignElements(elements, ['a', 'b', 'c'], 'bottom').map((e) => e.y! + e.height!)).toEqual(
      [90, 90, 90],
    )
  })

  it('等距分布保持首尾不动', () => {
    const result = alignElements(elements, ['a', 'b', 'c'], 'hdistribute')
    expect(result[0]!.x).toBe(20)
    expect(result[2]!.x).toBe(100)
    // 总宽 90，三块占 40，空隙各 25 → b 在 20+10+25 = 55
    expect(result[1]!.x).toBe(55)
  })

  it('选中不足时不变，锁定的不动', () => {
    expect(alignElements(elements, ['a'], 'left')).toEqual(elements)
    expect(alignElements(elements, ['a', 'b', 'c'], 'hdistribute').length).toBe(3)
    expect(alignElements(elements, ['a', 'b'], 'hdistribute')).toEqual(elements)
    const locked = [{ ...elements[0]!, locked: true }, elements[1]!]
    expect(alignElements(locked, ['a', 'b'], 'right')[0]!.x).toBe(20)
  })
})

describe('层级', () => {
  const elements = [
    text('a', 0, 0, 1, 1, { z: 0 }),
    text('b', 0, 0, 1, 1, { z: 1 }),
    text('c', 0, 0, 1, 1, { z: 2 }),
  ]
  const zOf = (list: PrintElementV2[]) => Object.fromEntries(list.map((e) => [e.id, e.z]))

  it('上移 / 下移 / 置顶 / 置底', () => {
    expect(zOf(reorderElement(elements, 'a', 'up'))).toEqual({ a: 1, b: 0, c: 2 })
    expect(zOf(reorderElement(elements, 'c', 'down'))).toEqual({ a: 0, b: 2, c: 1 })
    expect(zOf(reorderElement(elements, 'a', 'top'))).toEqual({ a: 2, b: 0, c: 1 })
    expect(zOf(reorderElement(elements, 'c', 'bottom'))).toEqual({ a: 1, b: 2, c: 0 })
  })

  it('已在顶 / 底时不变', () => {
    expect(zOf(reorderElement(elements, 'c', 'up'))).toEqual({ a: 0, b: 1, c: 2 })
  })
})

describe('位置跟随', () => {
  const qr: PrintElementV2 = { id: 'q', type: 'qrcode', x: 0, y: 0, width: 10, height: 10 }
  const img: PrintElementV2 = { id: 'i', type: 'image', x: 0, y: 0, width: 10, height: 10 }
  const elements = [
    text('t', 0, 0),
    qr,
    img,
    { id: 'l', type: 'line', x1: 0, y1: 0, x2: 5, y2: 0 } as PrintElementV2,
  ]

  it('目标只能是文本、线条、矩形、表格，不含图片与二维码', () => {
    expect(
      followTargets(elements, 'q')
        .map((e) => e.id)
        .sort(),
    ).toEqual(['l', 't'])
    expect(followTargets(elements, 't')).toEqual([])
  })

  it('设置与取消；非法目标忽略', () => {
    const set = setFollow(elements, 'q', 't')
    expect(set.find((e) => e.id === 'q')!.followId).toBe('t')
    expect(setFollow(set, 'q', null).find((e) => e.id === 'q')!.followId).toBeNull()
    expect(setFollow(elements, 'q', 'i')).toEqual(elements)
  })

  it('目标被删除时跟随自动关闭', () => {
    const set = setFollow(elements, 'q', 't')
    expect(removeElements(set, ['t']).find((e) => e.id === 'q')!.followId).toBeNull()
  })
})

describe('复制粘贴', () => {
  it('副本新 ID、整体偏移并限制在区域内，副本之间的跟随保留', () => {
    const a = text('a', 190, 280)
    const q: PrintElementV2 = {
      id: 'q',
      type: 'qrcode',
      x: 190,
      y: 270,
      width: 10,
      height: 10,
      followId: 'a',
    }
    const { elements, added } = pasteElements([a, q], [a, q], area)
    expect(added).toHaveLength(2)
    expect(new Set(elements.map((e) => e.id)).size).toBe(4)
    const copies = elements.filter((e) => added.includes(e.id))
    expect(copies.every((e) => e.x! + e.width! <= 200 && e.y! + e.height! <= 287)).toBe(true)
    const copyQr = copies.find((e) => e.type === 'qrcode')!
    expect(copyQr.followId).toBe(copies.find((e) => e.type === 'text')!.id)
  })

  it('指向未复制元素的跟随关闭，锁定状态不带过去', () => {
    const q: PrintElementV2 = {
      id: 'q',
      type: 'qrcode',
      x: 20,
      y: 20,
      width: 10,
      height: 10,
      followId: 'a',
      locked: true,
    }
    const { elements, added } = pasteElements([text('a', 0, 0), q], [q], area)
    const copy = elements.find((e) => e.id === added[0])!
    expect(copy.followId).toBeNull()
    expect(copy.locked).toBe(false)
  })

  it('动态列表已有一个时不再粘贴第二个', () => {
    const table = createElement('dynamicTable', [], area)
    expect(pasteElements([table], [table], area).added).toEqual([])
  })
})

describe('框选', () => {
  it('与选框相交的元素', () => {
    const elements = [text('a', 10, 10), text('b', 100, 100)]
    expect(elementsInRect(elements, { x: 0, y: 0, width: 25, height: 25 })).toEqual(['a'])
  })
})

describe('撤销重做', () => {
  it('撤销、重做与新操作丢弃重做栈', () => {
    const history = createHistory('s0')
    history.push('s1')
    history.push('s2')
    expect(history.undo()).toBe('s1')
    expect(history.canRedo).toBe(true)
    expect(history.redo()).toBe('s2')
    history.undo()
    history.push('s3')
    expect(history.canRedo).toBe(false)
    expect(history.undo()).toBe('s1')
  })

  it('最多 50 步，相同状态不入栈，reset 清空', () => {
    const history = createHistory(0)
    for (let i = 1; i <= 60; i++) history.push(i)
    history.push(60)
    let steps = 0
    while (history.undo() !== undefined) steps++
    expect(steps).toBe(50)
    history.reset(9)
    expect(history.canUndo).toBe(false)
    expect(history.canRedo).toBe(false)
  })
})
