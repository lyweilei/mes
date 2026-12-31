import type { Component } from 'vue'

/** 页面组件的懒加载函数 */
export type PageLoader = () => Promise<{ default: Component }>

/**
 * 前端模块定义：与后端模块一一对应。
 * 菜单与路由由后端元数据驱动，前端模块只登记「页面 key → 组件」映射（07 规范 §4）。
 */
export interface AppModuleDefinition {
  /** 模块编码，与后端模块编码一致，如 `basedata` */
  code: string
  /** 页面 key（`<模块>.<对象>.<页面>`）→ 页面组件 */
  pages: Record<string, PageLoader>
  /** 页面 key → 该页面对应的可打印业务对象代码；登记后顶栏显示「打印模板」按钮 */
  printObjects?: Record<string, string>
}

const MODULE_CODE_PATTERN = /^[a-z][a-z0-9_]*$/
const PAGE_KEY_SEGMENT = '[a-z][a-z0-9_]*'

export function defineModule(definition: AppModuleDefinition): AppModuleDefinition {
  const { code, pages } = definition
  if (!MODULE_CODE_PATTERN.test(code)) {
    throw new Error(`Invalid module code "${code}"`)
  }
  const pageKeyPattern = new RegExp(`^${code}\\.${PAGE_KEY_SEGMENT}\\.${PAGE_KEY_SEGMENT}$`)
  for (const key of Object.keys(pages)) {
    if (!pageKeyPattern.test(key)) {
      throw new Error(
        `Invalid page key "${key}" in module "${code}", expected "${code}.<object>.<page>"`,
      )
    }
  }
  for (const key of Object.keys(definition.printObjects ?? {})) {
    if (!(key in pages)) {
      throw new Error(`printObjects key "${key}" is not a page of module "${code}"`)
    }
  }
  return definition
}

/** 汇总所有模块的「页面 key → 打印对象」 */
export function createPrintObjectMap(modules: readonly AppModuleDefinition[]): Map<string, string> {
  return new Map(modules.flatMap((mod) => Object.entries(mod.printObjects ?? {})))
}

/** 汇总所有模块的页面，模块编码或页面 key 重复时报错 */
export function createPageRegistry(
  modules: readonly AppModuleDefinition[],
): Map<string, PageLoader> {
  const registry = new Map<string, PageLoader>()
  const codes = new Set<string>()
  for (const mod of modules) {
    if (codes.has(mod.code)) {
      throw new Error(`Duplicate module code "${mod.code}"`)
    }
    codes.add(mod.code)
    for (const [key, loader] of Object.entries(mod.pages)) {
      registry.set(key, loader)
    }
  }
  return registry
}
