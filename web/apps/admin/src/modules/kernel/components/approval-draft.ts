import type { ApprovalNodeDto, SaveApprovalFlowRequest } from '@mes/api-client'
import type { FieldError } from '@mes/shared'

/** 与后端 `ApprovalWire` 一致的上限 */
export const MAX_NODES = 20
export const MAX_LEVEL = 10
export const MAX_USERS_PER_NODE = 50

export const NODE_KINDS = ['user', 'role', 'superior', 'department_leader'] as const
export type NodeKind = (typeof NODE_KINDS)[number]
export const SIGN_MODES = ['all', 'any'] as const

/** 只有「指定用户」「角色」会产生多个审批人，签署方式才有意义 */
export function hasSignMode(kind: string | null | undefined): boolean {
  return kind === 'user' || kind === 'role'
}

/** 新增节点的初始值 */
export function emptyNode(kind: NodeKind = 'user'): ApprovalNodeDto {
  switch (kind) {
    case 'user':
      return { kind, signMode: 'all', userIds: [] }
    case 'role':
      return { kind, signMode: 'all', roleId: null }
    case 'superior':
      return { kind, signMode: 'all', level: 1 }
    case 'department_leader':
      return { kind, signMode: 'all', departmentId: null }
  }
}

/** 切换节点类型：保留签署方式，清掉其他类型的属性 */
export function changeKind(node: ApprovalNodeDto, kind: NodeKind): ApprovalNodeDto {
  return { ...emptyNode(kind), signMode: node.signMode ?? 'all' }
}

/** 只带该类型用到的属性；单人节点（上级、部门负责人）的签署方式固定为会签 */
export function cleanNode(node: ApprovalNodeDto): ApprovalNodeDto {
  const signMode = hasSignMode(node.kind) ? (node.signMode ?? 'all') : 'all'
  switch (node.kind) {
    case 'user':
      return { kind: 'user', signMode, userIds: [...(node.userIds ?? [])] }
    case 'role':
      return { kind: 'role', signMode, roleId: node.roleId || null }
    case 'superior':
      return { kind: 'superior', signMode, level: node.level ?? 1 }
    default:
      return { kind: 'department_leader', signMode, departmentId: node.departmentId || null }
  }
}

export function toSaveRequest(
  isEnabled: boolean,
  nodes: readonly ApprovalNodeDto[],
  version: number | null | undefined,
): SaveApprovalFlowRequest {
  return { isEnabled, nodes: nodes.map(cleanNode), version: version ?? null }
}

function error(field: string, key: string, args?: Record<string, number>): FieldError {
  return { field, code: key, messageKey: key, ...(args ? { args } : {}) }
}

/** 提交前的本地校验，路径同后端 `ApprovalWire.FromDtos`；关闭审批流时允许没有节点 */
export function validateNodes(isEnabled: boolean, nodes: readonly ApprovalNodeDto[]): FieldError[] {
  if (isEnabled && nodes.length === 0) {
    return [error('nodes', 'validation.required')]
  }
  if (nodes.length > MAX_NODES) {
    return [error('nodes', 'validation.max', { max: MAX_NODES })]
  }
  const errors: FieldError[] = []
  nodes.forEach((node, index) => {
    const path = `nodes[${index}]`
    if (node.kind === 'user') {
      const count = new Set(node.userIds ?? []).size
      if (count === 0) {
        errors.push(error(`${path}.userIds`, 'validation.required'))
      } else if (count > MAX_USERS_PER_NODE) {
        errors.push(error(`${path}.userIds`, 'validation.max', { max: MAX_USERS_PER_NODE }))
      }
    } else if (node.kind === 'role') {
      if (!node.roleId) {
        errors.push(error(`${path}.roleId`, 'validation.required'))
      }
    } else if (node.kind === 'superior') {
      const level = node.level
      if (level === null || level === undefined || level < 1 || level > MAX_LEVEL) {
        errors.push(error(`${path}.level`, 'validation.max', { max: MAX_LEVEL }))
      }
    }
  })
  return errors
}

/** 把节点向上 / 下移动一位，越界时原样返回 */
export function moveNode(
  nodes: readonly ApprovalNodeDto[],
  index: number,
  offset: -1 | 1,
): ApprovalNodeDto[] {
  const target = index + offset
  const copy = [...nodes]
  if (target < 0 || target >= copy.length) {
    return copy
  }
  const [item] = copy.splice(index, 1)
  copy.splice(target, 0, item as ApprovalNodeDto)
  return copy
}
