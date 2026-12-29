import { defineComponent, h, type Component } from 'vue'

import RecordListPage from './RecordListPage.vue'
import RecordSfListPage from './RecordSfListPage.vue'
import RecordTreePage from './RecordTreePage.vue'
import type { RecordPageConfig } from './types'

function pageOf(
  name: string,
  config: RecordPageConfig,
  page: Component,
): Promise<{ default: Component }> {
  return Promise.resolve({
    default: defineComponent({
      name: `${name}_${config.objectCode.replace(/\W/g, '_')}`,
      render: () => h(page, { config }),
    }),
  })
}

/** 由配置生成页面组件，登记到模块的页面映射里：`'sample.voucher.list': () => recordPage(config)` */
export function recordPage(config: RecordPageConfig): Promise<{ default: Component }> {
  return pageOf('RecordPage', config, config.tree ? RecordTreePage : RecordListPage)
}

/**
 * 增强表格版记录页（SfListPage 骨架：视图标签、查询字段、批量操作、字段配置等）：
 * `'basedata.unit.list': () => recordSfPage(config)`
 */
export function recordSfPage(config: RecordPageConfig): Promise<{ default: Component }> {
  return pageOf('RecordSfPage', config, RecordSfListPage)
}
