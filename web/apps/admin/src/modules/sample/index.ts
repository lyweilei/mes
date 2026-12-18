import { defineModule } from '@/platform/module/define-module'
import { recordPage } from '@/platform/record-page/define-record-page'

import { voucherPage } from './pages/voucher-page'

export default defineModule({
  code: 'sample',
  pages: {
    // FE-406：路由 /sample/voucher；页面由配置生成，不手写 CRUD
    'sample.voucher.list': () => recordPage(voucherPage),
  },
})
