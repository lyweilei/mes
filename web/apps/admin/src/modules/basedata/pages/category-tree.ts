import type { MaterialCategoryDto } from '@mes/api-client'

export interface CategoryNode extends MaterialCategoryDto {
  children: CategoryNode[]
}

/** 把平铺的物料分类按 `parentId` 组树（ADR 0030）；上级不在列表里的按根节点处理，避免分类凭空消失 */
export function buildCategoryTree(items: readonly MaterialCategoryDto[]): CategoryNode[] {
  const nodes = new Map<string, CategoryNode>(items.map((i) => [i.id, { ...i, children: [] }]))
  const roots: CategoryNode[] = []
  for (const node of nodes.values()) {
    const parent = node.parentId ? nodes.get(node.parentId) : undefined
    ;(parent ? parent.children : roots).push(node)
  }
  return roots
}

/** 按编码 / 名称关键字过滤，保留命中节点的所有上级 */
export function filterCategoryTree(tree: readonly CategoryNode[], keyword: string): CategoryNode[] {
  const needle = keyword.trim().toLowerCase()
  if (needle === '') {
    return [...tree]
  }
  return tree.flatMap((node) => {
    const children = filterCategoryTree(node.children, needle)
    const hit = node.code.toLowerCase().includes(needle) || node.name.toLowerCase().includes(needle)
    return hit || children.length > 0 ? [{ ...node, children: hit ? node.children : children }] : []
  })
}

/** 自己及全部下级的 ID：选上级时要排除，避免形成环（后端也会拒绝，见 `TreeRules`） */
export function selfAndDescendantIds(
  items: readonly MaterialCategoryDto[],
  id: string,
): Set<string> {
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
