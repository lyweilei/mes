import type { DepartmentDto } from '@mes/api-client'

export interface DepartmentNode extends DepartmentDto {
  children: DepartmentNode[]
}

/**
 * 把平铺的部门列表按 `parentId` 组树（ADR 0025 #2）。同级保持接口顺序（按编码）；
 * 上级不在列表里的（如数据范围之外）按根节点处理，避免部门凭空消失。
 */
export function buildDepartmentTree(items: readonly DepartmentDto[]): DepartmentNode[] {
  const nodes = new Map<string, DepartmentNode>(items.map((i) => [i.id, { ...i, children: [] }]))
  const roots: DepartmentNode[] = []
  for (const node of nodes.values()) {
    const parent = node.parentId ? nodes.get(node.parentId) : undefined
    ;(parent ? parent.children : roots).push(node)
  }
  return roots
}

/** 按编码 / 名称关键字过滤，保留命中节点的所有上级，使命中项仍在树中的位置 */
export function filterDepartmentTree(
  tree: readonly DepartmentNode[],
  keyword: string,
): DepartmentNode[] {
  const needle = keyword.trim().toLowerCase()
  if (needle === '') {
    return [...tree]
  }
  return tree.flatMap((node) => {
    const children = filterDepartmentTree(node.children, needle)
    const hit = node.code.toLowerCase().includes(needle) || node.name.toLowerCase().includes(needle)
    return hit || children.length > 0 ? [{ ...node, children: hit ? node.children : children }] : []
  })
}

/** 自己及全部下级的 ID：选上级时要排除，避免形成环（后端也会拒绝，见 `DepartmentTree`） */
export function selfAndDescendantIds(items: readonly DepartmentDto[], id: string): Set<string> {
  const childrenOf = new Map<string, string[]>()
  for (const item of items) {
    if (item.parentId) {
      childrenOf.set(item.parentId, [...(childrenOf.get(item.parentId) ?? []), item.id])
    }
  }
  const result = new Set<string>()
  const stack = [id]
  for (let next = stack.pop(); next !== undefined; next = stack.pop()) {
    if (!result.has(next)) {
      result.add(next)
      stack.push(...(childrenOf.get(next) ?? []))
    }
  }
  return result
}
