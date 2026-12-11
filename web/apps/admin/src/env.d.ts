/// <reference types="vite/client" />

import 'vue-router'

declare module 'vue-router' {
  interface RouteMeta {
    /** 无需登录即可访问（登录页等） */
    public?: boolean
  }
}
