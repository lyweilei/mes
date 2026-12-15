import type { BomExpandNode } from '@mes/api-client'
import { describe, expect, it } from 'vitest'

import { buildBomTree, circularPathOf, flattenBomTree, isValidBaseQuantity } from './bom-tree'

function node(key: string, level: number, parentKey: string | null = null): BomExpandNode {
  return {
    key,
    parentKey,
    level,
    bomId: 'b',
    lineNo: 1,
    materialId: key,
    materialCode: key.toUpperCase(),
    materialName: key,
    materialType: 'raw',
    uomName: 'pcs',
    hasChildren: false,
  }
}

describe('buildBomTree / flattenBomTree', () => {
  const nodes = [
    node('a', 1),
    node('a1', 2, 'a'),
    node('b', 1),
    node('a2', 2, 'a'),
    node('a11', 3, 'a1'),
  ]

  it('按 parentKey 还原树，同级保持原有先后', () => {
    const tree = buildBomTree(nodes)
    expect(tree.map((row) => row.key)).toEqual(['a', 'b'])
    expect(tree[0]!.children.map((row) => row.key)).toEqual(['a1', 'a2'])
    expect(tree[0]!.children[0]!.children.map((row) => row.key)).toEqual(['a11'])
  })

  it('平铺为先序遍历，且不带 children', () => {
    const flat = flattenBomTree(buildBomTree(nodes))
    expect(flat.map((row) => row.key)).toEqual(['a', 'a1', 'a11', 'a2', 'b'])
    expect(flat.every((row) => !('children' in row))).toBe(true)
  })

  it('父节点缺失或自指的节点当作根，不丢行', () => {
    const tree = buildBomTree([node('x', 2, 'missing'), node('y', 1, 'y')])
    expect(tree.map((row) => row.key)).toEqual(['x', 'y'])
  })
})

describe('isValidBaseQuantity', () => {
  it.each(['1', '10', '0.5', '123456789012.123456'])('接受 %s', (value) => {
    expect(isValidBaseQuantity(value)).toBe(true)
  })
  it.each(['', '0', '0.000', '-1', '1.1234567', '1e3', 'abc', '1.'])('拒绝 %s', (value) => {
    expect(isValidBaseQuantity(value)).toBe(false)
  })
})

describe('circularPathOf', () => {
  it('取出循环引用错误的物料链', () => {
    const errors = [
      { code: 'validation.min', args: { min: '1' } },
      { code: 'basedata.bom.circular_reference', args: { path: 'A → B → A' } },
    ]
    expect(circularPathOf(errors, 'basedata.bom.circular_reference')).toBe('A → B → A')
  })
  it('没有时返回 null', () => {
    expect(circularPathOf(undefined, 'x')).toBeNull()
    expect(circularPathOf([{ code: 'x' }], 'x')).toBeNull()
  })
})
