import { describe, expect, it } from 'vitest'

import {
  changeKind,
  cleanNode,
  emptyNode,
  hasSignMode,
  moveNode,
  toSaveRequest,
  validateNodes,
} from './approval-draft'

describe('approval-draft', () => {
  it('切换类型保留签署方式并清掉其他属性', () => {
    const node = { kind: 'user', signMode: 'any', userIds: ['u1'] }
    expect(changeKind(node, 'role')).toEqual({ kind: 'role', signMode: 'any', roleId: null })
  })

  it('单人节点保存时签署方式固定为会签，并只带该类型的属性', () => {
    expect(cleanNode({ kind: 'superior', signMode: 'any', level: 2, roleId: 'r' })).toEqual({
      kind: 'superior',
      signMode: 'all',
      level: 2,
    })
    expect(hasSignMode('department_leader')).toBe(false)
    expect(hasSignMode('role')).toBe(true)
  })

  it('清空部门后保存为 null，而不是空字符串', () => {
    expect(cleanNode({ kind: 'department_leader', departmentId: '' })).toEqual({
      kind: 'department_leader',
      signMode: 'all',
      departmentId: null,
    })
  })

  it('保存请求带回版本', () => {
    expect(toSaveRequest(true, [emptyNode('superior')], 3)).toEqual({
      isEnabled: true,
      nodes: [{ kind: 'superior', signMode: 'all', level: 1 }],
      version: 3,
    })
  })

  it('启用时必须有节点，关闭时可以为空', () => {
    expect(validateNodes(true, []).map((e) => e.field)).toEqual(['nodes'])
    expect(validateNodes(false, [])).toEqual([])
  })

  it('按节点路径报告缺少用户、角色与越界级数', () => {
    const errors = validateNodes(true, [
      emptyNode('user'),
      emptyNode('role'),
      { kind: 'superior', level: 11 },
      { kind: 'superior', level: 10 },
      emptyNode('department_leader'),
    ])
    expect(errors.map((e) => e.field)).toEqual([
      'nodes[0].userIds',
      'nodes[1].roleId',
      'nodes[2].level',
    ])
  })

  it('移动节点越界时原样返回', () => {
    const nodes = [emptyNode('user'), emptyNode('role')]
    expect(moveNode(nodes, 0, -1)).toEqual(nodes)
    expect(moveNode(nodes, 0, 1).map((n) => n.kind)).toEqual(['role', 'user'])
  })
})
