import type { RecordPageConfig } from '@/platform/record-page/types'
import { saveFile } from '@/platform/api/download'

/** 样例单据的业务对象代码（BE-408） */
export const VOUCHER_OBJECT = 'sample.voucher'

/**
 * 样例单据页（FE-406）：不手写 CRUD，只把生成客户端的方法对到通用记录页。
 * 列、筛选、表单控件来自后端 Schema，状态动作来自后端状态机。
 */
export const voucherPage: RecordPageConfig = {
  objectCode: VOUCHER_OBJECT,
  permission: 'sample.voucher',
  workflow: {
    statusField: 'status',
    handled: ['submit', 'complete', 'cancel'],
    confirm: ['cancel'],
  },
  source: (api) => ({
    query: (request) => api.sample.queryVouchers(request),
    exportData: async (request) => {
      saveFile(await api.sample.exportVouchers(request), 'vouchers.xlsx')
    },
    get: (id) => api.sample.getVoucher(id),
    create: (request) => api.sample.createVoucher(request),
    update: (id, request) => api.sample.updateVoucher(id, request),
    remove: (id) => api.sample.deleteVoucher(id),
    loadActions: (id) => api.sample.getVoucherActions(id),
    fire: (id, action, version) => {
      const body = { version }
      switch (action) {
        case 'submit':
          return api.sample.submitVoucher(id, body)
        case 'complete':
          return api.sample.completeVoucher(id, body)
        default:
          return api.sample.cancelVoucher(id, body)
      }
    },
  }),
}
