/// <reference types="vite/client" />

import 'vue-router'

declare module 'vue-router' {
  interface RouteMeta {
    /** 无需登录即可访问（登录页等） */
    public?: boolean
    /** 该页面对应的可打印业务对象（顶栏「打印模板」按钮据此加载模板），来自模块的 `printObjects` 登记 */
    printObject?: string
  }
}
