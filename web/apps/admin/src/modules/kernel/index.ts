import { defineModule } from '@/platform/module/define-module'

export default defineModule({
  code: 'kernel',
  pages: {
    'kernel.workbench.home': () => import('./pages/WorkbenchHomePage.vue'),
  },
})
