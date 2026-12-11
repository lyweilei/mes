import type { DepartmentDto } from '@mes/api-client'
import { describe, expect, it } from 'vitest'

import { buildDepartmentTree, filterDepartmentTree, selfAndDescendantIds } from './department-tree'

function dep(id: string, parentId: string | null = null, name = id): DepartmentDto {
  return {
    id,
    code: id.toUpperCase(),
    name,
    parentId,
    isEnabled: true,
    version: 1,
    createdAt: '',
    updatedAt: '',
  }
}

const items = [dep('a'), dep('b', 'a'), dep('c', 'b'), dep('d', 'a', '装配'), dep('x')]

describe('department-tree', () => {
  it('按 parentId 组树，同级保持原顺序', () => {
    const tree = buildDepartmentTree(items)
    expect(tree.map((n) => n.id)).toEqual(['a', 'x'])
    expect(tree[0]?.children.map((n) => n.id)).toEqual(['b', 'd'])
    expect(tree[0]?.children[0]?.children.map((n) => n.id)).toEqual(['c'])
  })

  it('上级不在列表里时作为根节点', () => {
    expect(buildDepartmentTree([dep('b', 'missing')]).map((n) => n.id)).toEqual(['b'])
  })

  it('过滤保留命中节点的上级；上级命中则保留全部下级', () => {
    const tree = buildDepartmentTree(items)
    const byCode = filterDepartmentTree(tree, 'c')
    expect(byCode.map((n) => n.id)).toEqual(['a'])
    expect(byCode[0]?.children.map((n) => n.id)).toEqual(['b'])

    const byName = filterDepartmentTree(tree, '装配')
    expect(byName[0]?.children.map((n) => n.id)).toEqual(['d'])

    expect(filterDepartmentTree(tree, 'A')[0]?.children).toHaveLength(2)
    expect(filterDepartmentTree(tree, ' ')).toHaveLength(2)
    expect(filterDepartmentTree(tree, 'zzz')).toEqual([])
  })

  it('自己及全部下级', () => {
    expect([...selfAndDescendantIds(items, 'b')].sort()).toEqual(['b', 'c'])
    expect([...selfAndDescendantIds(items, 'a')].sort()).toEqual(['a', 'b', 'c', 'd'])
  })
})
