import type { AppModuleDefinition } from '@/platform/module/define-module'

/**
 * 自动收集 `modules/<模块>/index.ts` 的模块定义。
 * 只有应用入口知道具体模块；platform 与 router 只依赖注册表，不引用 modules。
 */
const definitions = import.meta.glob<AppModuleDefinition>('../modules/*/index.ts', {
  eager: true,
  import: 'default',
})

export const appModules: readonly AppModuleDefinition[] = Object.values(definitions)
