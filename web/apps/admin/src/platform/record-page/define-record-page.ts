import { defineComponent, h, type Component } from 'vue'

import RecordListPage from './RecordListPage.vue'
import RecordTreePage from './RecordTreePage.vue'
import type { RecordPageConfig } from './types'

/** 由配置生成页面组件，登记到模块的页面映射里：`'sample.voucher.list': () => recordPage(config)` */
export function recordPage(config: RecordPageConfig): Promise<{ default: Component }> {
  return Promise.resolve({
    default: defineComponent({
      name: `RecordPage_${config.objectCode.replace(/\W/g, '_')}`,
      render: () => h(config.tree ? RecordTreePage : RecordListPage, { config }),
    }),
  })
}
