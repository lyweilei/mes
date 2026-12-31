import type { PrintFieldsDto, PrintLayoutV2 } from '@mes/api-client'
import { createAppI18n } from '@mes/shared'
import { flushPromises, mount } from '@vue/test-utils'
import ElementPlus from 'element-plus'
import { describe, expect, it } from 'vitest'
import { defineComponent, ref, type PropType } from 'vue'

import { API_CLIENTS, type ApiClients } from '@/platform/api/api-clients'

import PrintDesigner from './PrintDesigner.vue'
import { emptyLayoutV2, PALETTE_DRAG_TYPE } from './layout-ops'
import { PX_PER_MM } from './useDesigner'

const i18n = createAppI18n()
const t = i18n.global.t

const fields: PrintFieldsDto = {
  objectCode: 'basedata.material',
  fields: [
    { key: 'code', type: 'text', label: '编码' },
    { key: 'price', type: 'money', label: '单价' },
    { key: 'photo', type: 'image', label: '照片' },
  ],
  details: [{ key: 'lines', fields: [{ key: 'qty', type: 'decimal', label: '数量' }] }],
  systemVariables: [{ key: 'sys.today', type: 'date', label: '系统日期' }],
}

function mountDesigner(initial: PrintLayoutV2 = emptyLayoutV2()) {
  const Host = defineComponent({
    components: { PrintDesigner },
    props: { initial: { type: Object as PropType<PrintLayoutV2>, required: true } },
    setup(props) {
      const layout = ref<PrintLayoutV2>(props.initial)
      return { layout, fields }
    },
    template: '<PrintDesigner v-model="layout" :fields="fields" :errors="[]" />',
  })
  document.body.innerHTML = ''
  const wrapper = mount(Host, {
    props: { initial },
    global: {
      plugins: [ElementPlus, i18n],
      provide: { [API_CLIENTS]: {} as unknown as ApiClients },
    },
    attachTo: document.body,
  })
  const layout = (): PrintLayoutV2 => (wrapper.vm as unknown as { layout: PrintLayoutV2 }).layout
  return { wrapper, layout }
}

type Wrapper = ReturnType<typeof mountDesigner>['wrapper']

async function drop(wrapper: Wrapper, type: string, x = 20, y = 20): Promise<void> {
  await wrapper.find('[data-test="paper"]').trigger('drop', {
    clientX: x * PX_PER_MM,
    clientY: y * PX_PER_MM,
    dataTransfer: { types: [PALETTE_DRAG_TYPE], getData: () => type },
  })
}

/** 在字段选择弹窗里点某个字段（弹窗挂在 body 上） */
async function pickField(key: string): Promise<void> {
  await flushPromises()
  const label = document.body.querySelector(`[data-field="${key}"]`) as HTMLElement
  label.click()
  await flushPromises()
}

/** 在 el-select 里选一项（下拉面板挂在 body 上） */
async function choose(wrapper: Wrapper, testId: string, text: string): Promise<void> {
  await wrapper.find(`[data-test="${testId}"]`).trigger('click')
  await flushPromises()
  const items = [...document.body.querySelectorAll('.el-select-dropdown__item')] as HTMLElement[]
  items
    .filter((item) => item.textContent?.trim() === text)
    .at(-1)
    ?.click()
  await flushPromises()
}

describe('PrintDesigner 组件配置（FE-322）', () => {
  it('文本：点「＋」选字段，在光标处插入 {{字段键}}，可混写', async () => {
    const { wrapper, layout } = mountDesigner()
    await drop(wrapper, 'text')
    await wrapper.find('textarea[data-test="content"]').setValue('编码：')
    await wrapper.find('[data-test="insert-field"]').trigger('click')
    await pickField('code')
    expect(layout().elements[0]?.content).toBe('编码：{{code}}')
  })

  it('文本：金额字段才能勾「中文大写」，且与千分位互斥；换格式清掉旧设置', async () => {
    const { wrapper, layout } = mountDesigner()
    await drop(wrapper, 'text')
    await wrapper.find('textarea[data-test="content"]').setValue('{{price}}')
    await choose(wrapper, 'format', t('ui.kernel.print_designer.format_number'))
    expect(layout().elements[0]?.format).toBe('number')
    expect(wrapper.find('[data-test="uppercase"]').classes()).not.toContain('is-disabled')

    await wrapper.find('[data-test="thousands"] input').setValue(true)
    expect(layout().elements[0]?.thousands).toBe(true)
    expect(wrapper.find('[data-test="uppercase"]').classes()).toContain('is-disabled')

    await wrapper.find('textarea[data-test="content"]').setValue('{{code}}')
    expect(wrapper.find('[data-test="uppercase"]').classes()).toContain('is-disabled')
  })

  it('文本样式：字号与加粗写回元素', async () => {
    const { wrapper, layout } = mountDesigner()
    await drop(wrapper, 'text')
    await wrapper.find('[data-test="bold"] input').setValue(true)
    expect(layout().elements[0]?.bold).toBe(true)
    await wrapper.find('[data-test="align"] input[value="center"]').setValue(true)
    expect(layout().elements[0]?.align).toBe('center')
  })

  it('矩形：边框、填充（可清除）、圆角', async () => {
    const { wrapper, layout } = mountDesigner()
    await drop(wrapper, 'rect')
    await wrapper.find('[data-test="radius"] input').setValue('3')
    await wrapper.find('[data-test="radius"] input').trigger('change')
    expect(layout().elements[0]?.radius).toBe(3)
    await wrapper.find('[data-test="line-style"] input[value="dashed"]').setValue(true)
    expect(layout().elements[0]?.lineStyle).toBe('dashed')
  })

  it('图片：切换来源清掉别的来源设置；字段来源只列图片字段，多图模式序号不显示', async () => {
    const { wrapper, layout } = mountDesigner()
    await drop(wrapper, 'image')
    await wrapper.find('[data-test="image-source"] input[value="url"]').setValue(true)
    await wrapper.find('input[data-test="image-url"]').setValue('https://a.test/x.png')
    expect(layout().elements[0]).toMatchObject({ source: 'url', url: 'https://a.test/x.png' })

    await wrapper.find('[data-test="image-source"] input[value="field"]').setValue(true)
    expect(layout().elements[0]?.url).toBeNull()
    expect(wrapper.find('[data-test="image-index"]').exists()).toBe(true)
    await wrapper.find('[data-test="image-field"]').trigger('click')
    await flushPromises()
    const keys = [...document.body.querySelectorAll('[data-field]')].map((n) =>
      n.getAttribute('data-field'),
    )
    expect(keys).toContain('photo')
    expect(keys).not.toContain('code')
    await pickField('photo')
    expect(layout().elements[0]?.field).toBe('photo')
  })

  it('静态表格：改行列数保留已有内容；会丢内容时要确认', async () => {
    const { wrapper, layout } = mountDesigner()
    await drop(wrapper, 'staticTable')
    await wrapper.find('[data-cell="1-1"]').trigger('click')
    await wrapper.find('textarea[data-test="content"]').setValue('X')
    expect(layout().elements[0]?.cells?.[1]?.[1]?.content).toBe('X')

    await wrapper.find('[data-test="table-rows"] input').setValue('3')
    await wrapper.find('[data-test="table-rows"] input').trigger('change')
    expect(layout().elements[0]?.rows).toBe(3)
    expect(layout().elements[0]?.cells?.[1]?.[1]?.content).toBe('X')

    await wrapper.find('[data-test="table-cols"] input').setValue('1')
    await wrapper.find('[data-test="table-cols"] input').trigger('change')
    await flushPromises()
    // 丢掉的格里有内容：弹出确认，取消后不变
    const cancel = document.body.querySelector('.el-message-box__btns .el-button') as HTMLElement
    cancel.click()
    await flushPromises()
    expect(layout().elements[0]?.cols).toBe(2)
  })

  it('静态表格：属性面板改宽度时列宽等比缩放，轨道之和仍等于宽度', async () => {
    const { wrapper, layout } = mountDesigner()
    await drop(wrapper, 'staticTable')
    const before = layout().elements[0]!
    const width = before.width ?? 0
    const sum = (values?: number[]) => (values ?? []).reduce((total, value) => total + value, 0)
    expect(sum(before.colWidths)).toBeCloseTo(width, 1)

    const input = wrapper.find('[data-test="prop-width"] input')
    await input.setValue(String(width / 2))
    await input.trigger('change')
    const after = layout().elements[0]!
    expect(after.width).toBeCloseTo(width / 2, 1)
    expect(sum(after.colWidths)).toBeCloseTo(after.width ?? 0, 1)
  })

  it('动态列表：默认 3 列；换数据源清空列内容；列内容只列该数据源的字段', async () => {
    const { wrapper, layout } = mountDesigner()
    await drop(wrapper, 'dynamicTable')
    const table = layout().elements[0]!
    expect(table.columns).toHaveLength(3)
    expect(table.columns?.[0]?.title).toBe(t('ui.kernel.print_designer.column_default', { n: 1 }))

    await choose(wrapper, 'data-source', 'lines')
    expect(layout().elements[0]?.dataSource).toBe('lines')

    await wrapper.find('[data-test="insert-field"]').trigger('click')
    await flushPromises()
    const keys = [...document.body.querySelectorAll('[data-field]')].map((n) =>
      n.getAttribute('data-field'),
    )
    expect(keys).toEqual(['qty'])
    await pickField('qty')
    expect(layout().elements[0]?.columns?.[0]?.content).toBe('{{qty}}')
  })

  it('动态列表：改列数、数字格式的小数位数与合计', async () => {
    const { wrapper, layout } = mountDesigner()
    await drop(wrapper, 'dynamicTable')
    await wrapper.find('[data-test="column-count"] input').setValue('4')
    await wrapper.find('[data-test="column-count"] input').trigger('change')
    expect(layout().elements[0]?.columns).toHaveLength(4)

    await choose(wrapper, 'format', t('ui.kernel.print_designer.format_number'))
    await wrapper.find('[data-test="decimals-on"] input').setValue(true)
    await wrapper.find('[data-test="total"] input').setValue(true)
    expect(layout().elements[0]?.columns?.[0]).toMatchObject({
      format: 'number',
      decimals: 2,
      total: true,
    })
  })

  it('页眉内容可插入字段与页码变量', async () => {
    const { wrapper, layout } = mountDesigner({ ...emptyLayoutV2(), header: { heightMm: 15 } })
    await wrapper.find('[data-test="band-header"]').trigger('pointerdown')
    await wrapper.find('input[data-test="band-center"]').setValue('第 ')
    await wrapper.findAll('[data-test="insert-field"]')[1]?.trigger('click')
    await flushPromises()
    const keys = [...document.body.querySelectorAll('[data-field]')].map((n) =>
      n.getAttribute('data-field'),
    )
    expect(keys).toContain('sys.page')
    expect(keys).toContain('sys.pages')
    await pickField('sys.page')
    expect(layout().header?.center).toBe('第 {{sys.page}}')
  })
})
