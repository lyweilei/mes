import type { PrintFieldsDto, PrintLayout } from '@mes/api-client'
import { createAppI18n } from '@mes/shared'
import { mount } from '@vue/test-utils'
import ElementPlus from 'element-plus'
import { describe, expect, it } from 'vitest'
import { defineComponent, nextTick, ref, type PropType } from 'vue'

import PrintDesigner from './PrintDesigner.vue'
import { emptyLayout } from './layout-model'

const i18n = createAppI18n()
const t = i18n.global.t

const fields: PrintFieldsDto = {
  objectCode: 'basedata.material',
  fields: [
    { key: 'code', type: 'text', labelKey: 'field.basedata.material.code' },
    { key: 'ext.color', type: 'text', label: '颜色' },
  ],
  details: [{ key: 'lines', fields: [{ key: 'qty', type: 'decimal', label: '数量' }] }],
}

function mountDesigner(initial: PrintLayout = emptyLayout()) {
  const Host = defineComponent({
    components: { PrintDesigner },
    props: { initial: { type: Object as PropType<PrintLayout>, required: true } },
    setup(props) {
      const layout = ref<PrintLayout>(props.initial)
      return { layout, fields }
    },
    template: '<PrintDesigner v-model="layout" :fields="fields" :errors="[]" />',
  })
  const wrapper = mount(Host, {
    props: { initial },
    global: { plugins: [ElementPlus, i18n] },
    attachTo: document.body,
  })
  const layout = (): PrintLayout => (wrapper.vm as unknown as { layout: PrintLayout }).layout
  return { wrapper, layout }
}

const tool = (wrapper: ReturnType<typeof mount>, type: string) =>
  wrapper.find(`[data-tool="${type}"]`)

describe('PrintDesigner', () => {
  it('点击工具栏添加元素并选中，属性面板可编辑', async () => {
    const { wrapper, layout } = mountDesigner()
    await tool(wrapper, 'text').trigger('click')
    expect(layout().elements).toHaveLength(1)
    expect(layout().elements[0]).toMatchObject({ type: 'text', band: 'body', id: 'e1' })
    expect(wrapper.find('[data-element="e1"]').classes()).toContain('pd-el--selected')
    const textarea = wrapper.find('textarea')
    await textarea.setValue('编码：{{code}}')
    expect(layout().elements[0]?.text).toBe('编码：{{code}}')
    // 画布上字段键显示为字段名
    expect(wrapper.find('[data-element="e1"]').text()).toContain(
      `[${t('field.basedata.material.code')}]`,
    )
  })

  it('每个模板至多一个明细表：添加后按钮禁用', async () => {
    const { wrapper, layout } = mountDesigner()
    await tool(wrapper, 'table').trigger('click')
    expect(layout().elements[0]).toMatchObject({ type: 'table', band: 'body' })
    expect(tool(wrapper, 'table').attributes('disabled')).toBeDefined()
  })

  it('拖动元素按 0.5 毫米吸附移动，缩放改变宽高', async () => {
    const { wrapper, layout } = mountDesigner()
    await tool(wrapper, 'text').trigger('click')
    const el = wrapper.find('[data-element="e1"]')
    await el.trigger('mousedown', { button: 0, clientX: 100, clientY: 100 })
    window.dispatchEvent(new MouseEvent('mousemove', { clientX: 130, clientY: 115 }))
    window.dispatchEvent(new MouseEvent('mouseup'))
    // 缩放 3 px/mm：30px = 10mm，15px = 5mm
    expect(layout().elements[0]).toMatchObject({ x: 10, y: 5 })

    await wrapper
      .find('[data-test="resize"]')
      .trigger('mousedown', { button: 0, clientX: 0, clientY: 0 })
    window.dispatchEvent(new MouseEvent('mousemove', { clientX: 30, clientY: 0 }))
    window.dispatchEvent(new MouseEvent('mouseup'))
    expect(layout().elements[0]?.width).toBe(50)
  })

  it('方向键微调、Delete 删除', async () => {
    const { wrapper, layout } = mountDesigner()
    await tool(wrapper, 'text').trigger('click')
    const el = wrapper.find('[data-element="e1"]')
    await el.trigger('keydown', { key: 'ArrowRight' })
    await el.trigger('keydown', { key: 'ArrowDown', shiftKey: true })
    expect(layout().elements[0]).toMatchObject({ x: 1, y: 5 })
    await el.trigger('keydown', { key: 'Delete' })
    expect(layout().elements).toHaveLength(0)
  })

  it('页眉高度大于 0 才出现页眉区，元素可放入', async () => {
    const { wrapper, layout } = mountDesigner()
    expect(wrapper.find('[data-band="header"]').exists()).toBe(false)
    const input = wrapper.find('[data-test="header-height"] input')
    await input.setValue('20')
    await input.trigger('blur')
    await nextTick()
    expect(layout().paper.headerHeightMm).toBe(20)
    expect(wrapper.find('[data-band="header"]').exists()).toBe(true)
  })

  it('明细表选择明细后可按字段生成列', async () => {
    const { wrapper, layout } = mountDesigner({
      ...emptyLayout(),
      elements: [
        {
          id: 'e1',
          type: 'table',
          band: 'body',
          x: 0,
          y: 0,
          width: 190,
          detailKey: 'lines',
          columns: [],
        },
      ],
    })
    await wrapper.find('[data-element="e1"]').trigger('mousedown', { button: 0 })
    window.dispatchEvent(new MouseEvent('mouseup'))
    await wrapper.find('[data-test="generate-columns"]').trigger('click')
    expect(layout().elements[0]?.columns).toEqual([{ title: '数量', fieldKey: 'qty' }])
  })

  it('首次切到自定义纸张时宽高取当前尺寸，元素位置不丢', async () => {
    const { wrapper, layout } = mountDesigner({
      ...emptyLayout(),
      elements: [
        { id: 'e1', type: 'text', band: 'body', x: 30, y: 20, width: 40, height: 6, text: 'a' },
      ],
    })
    const select = wrapper.findComponent({ name: 'ElSelect' })
    select.vm.$emit('update:modelValue', 'custom')
    await nextTick()
    expect(layout().paper).toMatchObject({ size: 'custom', widthMm: 210, heightMm: 297 })
    expect(layout().elements[0]).toMatchObject({ x: 30, y: 20, width: 40 })
  })

  it('横向标准纸张切到自定义后实际尺寸不变', async () => {
    const { wrapper, layout } = mountDesigner({
      ...emptyLayout(),
      paper: { size: 'A4', orientation: 'landscape', marginMm: 10 },
    })
    wrapper.findComponent({ name: 'ElSelect' }).vm.$emit('update:modelValue', 'custom')
    await nextTick()
    expect(layout().paper).toMatchObject({
      size: 'custom',
      widthMm: 297,
      heightMm: 210,
      orientation: 'portrait',
    })
  })

  it('画布纸张宽度含页边距：内容区宽 + 两侧页边距 = 纸宽', async () => {
    const { wrapper } = mountDesigner()
    const style = wrapper.find('[data-test="page"]').attributes('style') ?? ''
    expect(style).toContain('width: 570px')
    expect(style).toContain('padding: 30px')
  })

  it('鼠标选中元素后元素获得焦点，键盘操作作用于它', async () => {
    const { wrapper } = mountDesigner()
    await tool(wrapper, 'text').trigger('click')
    await wrapper.find('[data-element="e1"]').trigger('mousedown', { button: 0 })
    window.dispatchEvent(new MouseEvent('mouseup'))
    expect(document.activeElement).toBe(wrapper.find('[data-element="e1"]').element)
  })

  it('线按形状画成细线或边框，不是实心块', async () => {
    const { wrapper } = mountDesigner({
      ...emptyLayout(),
      elements: [
        {
          id: 'a',
          type: 'line',
          band: 'body',
          x: 0,
          y: 0,
          width: 50,
          height: 30,
          shape: 'vertical',
        },
        { id: 'b', type: 'line', band: 'body', x: 0, y: 40, width: 50, height: 30 },
      ],
    })
    expect(wrapper.find('[data-element="a"]').classes()).toContain('pd-el--line-vertical')
    expect(wrapper.find('[data-element="b"]').classes()).toContain('pd-el--line-horizontal')
  })
})
