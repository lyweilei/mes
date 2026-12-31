import type { PrintFieldsDto, PrintLayoutV2 } from '@mes/api-client'
import { createAppI18n } from '@mes/shared'
import { mount } from '@vue/test-utils'
import ElementPlus from 'element-plus'
import { describe, expect, it } from 'vitest'
import { defineComponent, nextTick, ref, type PropType } from 'vue'

import PrintDesigner from './PrintDesigner.vue'
import { emptyLayoutV2, PALETTE_DRAG_TYPE } from './layout-ops'
import { PX_PER_MM } from './useDesigner'

const i18n = createAppI18n()
const t = i18n.global.t

const fields: PrintFieldsDto = {
  objectCode: 'basedata.material',
  fields: [{ key: 'code', type: 'text', labelKey: 'field.basedata.material.code' }],
  details: [],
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
  const wrapper = mount(Host, {
    props: { initial },
    global: { plugins: [ElementPlus, i18n] },
    attachTo: document.body,
  })
  const layout = (): PrintLayoutV2 => (wrapper.vm as unknown as { layout: PrintLayoutV2 }).layout
  return { wrapper, layout }
}

type Wrapper = ReturnType<typeof mountDesigner>['wrapper']

const mm = (value: number): number => value * PX_PER_MM

/** 模拟把组件库里的组件拖到画布上的落点（毫米，相对纸张左上角；jsdom 里纸张位置为 0,0） */
async function drop(wrapper: Wrapper, type: string, x: number, y: number): Promise<void> {
  await wrapper.find('[data-test="paper"]').trigger('drop', {
    clientX: mm(x),
    clientY: mm(y),
    dataTransfer: { types: [PALETTE_DRAG_TYPE], getData: () => type },
  })
}

const key = async (wrapper: Wrapper, init: KeyboardEventInit): Promise<void> => {
  await wrapper.find('[data-test="canvas"]').trigger('keydown', init)
}

describe('PrintDesigner（FE-321）', () => {
  it('从组件库拖入创建组件：落点在区域内、自动选中，属性面板显示通用配置', async () => {
    const { wrapper, layout } = mountDesigner()
    await drop(wrapper, 'text', 30, 40)

    expect(layout().elements).toHaveLength(1)
    expect(layout().elements[0]).toMatchObject({ type: 'text', id: 'e1', x: 30, y: 40 })
    expect(wrapper.find('[data-element="e1"]').classes()).toContain('is-selected')
    await wrapper.find('[data-test="content"]').setValue('编码：{{code}}')
    expect(layout().elements[0]?.content).toBe('编码：{{code}}')
    // 画布上字段键显示为字段名
    expect(wrapper.find('[data-element="e1"]').text()).toContain(
      `[${t('field.basedata.material.code')}]`,
    )
  })

  it('组件库不支持点击添加；落点超出边距时被限制在可放置区域内', async () => {
    const { wrapper, layout } = mountDesigner()
    await wrapper.find('[data-tool="text"]').trigger('click')
    expect(layout().elements).toHaveLength(0)

    await drop(wrapper, 'rect', 500, 500)
    const rect = layout().elements[0]!
    expect(rect.x! + rect.width!).toBeLessThanOrEqual(200)
    expect(rect.y! + rect.height!).toBeLessThanOrEqual(287)
  })

  it('每个模板至多一个动态列表：已有时组件库项不可拖、再拖入无效', async () => {
    const { wrapper, layout } = mountDesigner()
    await drop(wrapper, 'dynamicTable', 20, 20)
    expect(wrapper.find('[data-tool="dynamicTable"]').attributes('draggable')).toBe('false')
    await drop(wrapper, 'dynamicTable', 20, 80)
    expect(layout().elements).toHaveLength(1)
  })

  it('Delete 删除选中，Ctrl+Z 撤销、Ctrl+Y 重做', async () => {
    const { wrapper, layout } = mountDesigner()
    await drop(wrapper, 'text', 20, 20)
    await key(wrapper, { key: 'Delete' })
    expect(layout().elements).toHaveLength(0)
    await key(wrapper, { key: 'z', ctrlKey: true })
    expect(layout().elements).toHaveLength(1)
    await key(wrapper, { key: 'y', ctrlKey: true })
    expect(layout().elements).toHaveLength(0)
  })

  it('方向键微调 1 mm，Shift 为 10 mm；锁定的不动', async () => {
    const { wrapper, layout } = mountDesigner()
    await drop(wrapper, 'text', 30, 40)
    await key(wrapper, { key: 'ArrowRight' })
    await key(wrapper, { key: 'ArrowDown', shiftKey: true })
    expect(layout().elements[0]).toMatchObject({ x: 31, y: 50 })

    await wrapper.find('[data-test="locked"] input').setValue(true)
    await key(wrapper, { key: 'ArrowRight' })
    expect(layout().elements[0]?.x).toBe(31)
  })

  it('复制粘贴出副本，偏移后选中副本', async () => {
    const { wrapper, layout } = mountDesigner()
    await drop(wrapper, 'rect', 30, 40)
    await key(wrapper, { key: 'c', ctrlKey: true })
    await key(wrapper, { key: 'v', ctrlKey: true })
    expect(layout().elements).toHaveLength(2)
    expect(layout().elements[1]).toMatchObject({ id: 'e2', x: 35, y: 45 })
    expect(wrapper.find('[data-element="e2"]').classes()).toContain('is-selected')
  })

  it('拖动元素移动，整个手势只记一步撤销', async () => {
    const { wrapper, layout } = mountDesigner()
    await drop(wrapper, 'rect', 30, 40)
    const start = { clientX: mm(35), clientY: mm(45) }
    await wrapper.find('[data-element="e1"]').trigger('pointerdown', { button: 0, ...start })
    window.dispatchEvent(
      new MouseEvent('pointermove', {
        clientX: start.clientX + mm(10),
        clientY: start.clientY + mm(5),
      }),
    )
    window.dispatchEvent(
      new MouseEvent('pointermove', {
        clientX: start.clientX + mm(20),
        clientY: start.clientY + mm(10),
      }),
    )
    window.dispatchEvent(new MouseEvent('pointerup'))
    await nextTick()

    expect(layout().elements[0]).toMatchObject({ x: 50, y: 50 })
    await key(wrapper, { key: 'z', ctrlKey: true })
    expect(layout().elements[0]).toMatchObject({ x: 30, y: 40 })
  })

  it('拖手柄改变尺寸', async () => {
    const { wrapper, layout } = mountDesigner()
    await drop(wrapper, 'rect', 30, 40)
    const before = layout().elements[0]!
    await wrapper
      .find('[data-handle="se"]')
      .trigger('pointerdown', { button: 0, clientX: 0, clientY: 0 })
    window.dispatchEvent(new MouseEvent('pointermove', { clientX: mm(10), clientY: mm(6) }))
    window.dispatchEvent(new MouseEvent('pointerup'))
    await nextTick()

    expect(layout().elements[0]).toMatchObject({
      width: before.width! + 10,
      height: before.height! + 6,
    })
  })

  it('线条选中后有两个端点手柄，拖动端点改变线条', async () => {
    const { wrapper, layout } = mountDesigner()
    await drop(wrapper, 'line', 30, 40)
    expect(wrapper.findAll('[data-end]')).toHaveLength(2)
    expect(wrapper.find('[data-test="prop-width"]').exists()).toBe(false) // 线条没有宽高输入
    await wrapper.find('[data-end="1"]').trigger('pointerdown', { button: 0 })
    window.dispatchEvent(new MouseEvent('pointermove', { clientX: mm(100), clientY: mm(60) }))
    window.dispatchEvent(new MouseEvent('pointerup'))
    await nextTick()

    expect(layout().elements[0]).toMatchObject({ x1: 30, y1: 40, x2: 100, y2: 60 })
  })

  it('Shift 多选后可对齐，等距分布需要三个及以上', async () => {
    const { wrapper, layout } = mountDesigner()
    await drop(wrapper, 'rect', 30, 40)
    await drop(wrapper, 'rect', 80, 90)
    await wrapper.find('[data-element="e1"]').trigger('pointerdown', { button: 0, shiftKey: true })
    window.dispatchEvent(new MouseEvent('pointerup'))
    expect(wrapper.find('[data-test="align-left"]').exists()).toBe(true)
    expect(wrapper.find('[data-test="align-hdistribute"]').attributes('disabled')).toBeDefined()

    await wrapper.find('[data-test="align-left"]').trigger('click')
    expect(layout().elements.map((element) => element.x)).toEqual([30, 30])
  })

  it('跟随：图片 / 二维码可选文本等为目标，目标不能是图片或二维码', async () => {
    const { wrapper, layout } = mountDesigner()
    await drop(wrapper, 'text', 30, 20)
    await drop(wrapper, 'qrcode', 30, 60)
    expect(wrapper.find('[data-test="follow"]').exists()).toBe(true)
    expect(
      layout().elements.find((element) => element.type === 'qrcode')?.followId ?? null,
    ).toBeNull()
  })

  it('撤销重做按钮与缩放', async () => {
    const { wrapper, layout } = mountDesigner()
    expect(wrapper.find('[data-test="undo"]').attributes('disabled')).toBeDefined()
    await drop(wrapper, 'text', 20, 20)
    await wrapper.find('[data-test="undo"]').trigger('click')
    expect(layout().elements).toHaveLength(0)
    expect(wrapper.find('[data-test="redo"]').attributes('disabled')).toBeUndefined()

    expect(wrapper.find('[data-test="zoom"]').text()).toBe('100%')
    await wrapper.find('[data-test="zoom-in"]').trigger('click')
    expect(wrapper.find('[data-test="zoom"]').text()).toBe('110%')
    for (let i = 0; i < 12; i++) await wrapper.find('[data-test="zoom-out"]').trigger('click')
    expect(wrapper.find('[data-test="zoom"]').text()).toBe('10%')
  })

  it('纸张尺寸提示随模板配置变化；页眉页脚开关占用版面并缩小可放置区域', async () => {
    const { wrapper, layout } = mountDesigner()
    expect(wrapper.find('[data-test="paper-hint"]').text()).toContain('210 × 297')

    await wrapper.find('[data-test="header-on"]').trigger('click')
    expect(layout().header).toMatchObject({ heightMm: 15 })
    expect(wrapper.find('[data-test="band-header"]').exists()).toBe(true)

    // 拖到页眉区域内会被推到页眉下方
    await drop(wrapper, 'text', 20, 12)
    expect(layout().elements[0]!.y).toBeGreaterThanOrEqual(25)
  })

  it('点击页眉进入页眉设置，改高度后元素被拉回可放置区域', async () => {
    const { wrapper, layout } = mountDesigner({ ...emptyLayoutV2(), header: { heightMm: 15 } })
    await drop(wrapper, 'text', 20, 30)
    await wrapper.find('[data-test="band-header"]').trigger('pointerdown')
    await wrapper.find('[data-test="band-height"] input').setValue('40')
    await wrapper.find('[data-test="band-height"] input').trigger('change')
    expect(layout().header?.heightMm).toBe(40)
    expect(layout().elements[0]!.y).toBeGreaterThanOrEqual(50)
  })

  it('切换方向互换纸张宽高', async () => {
    const { wrapper, layout } = mountDesigner()
    await wrapper.find('[data-test="orientation"] input[value="landscape"]').setValue(true)
    expect([layout().paper.widthMm, layout().paper.heightMm]).toEqual([297, 210])
  })

  it('外层换了模板（新的版面对象）：选中与历史清空', async () => {
    const { wrapper } = mountDesigner()
    await drop(wrapper, 'text', 20, 20)
    ;(wrapper.vm as unknown as { layout: PrintLayoutV2 }).layout = emptyLayoutV2()
    await nextTick()
    expect(wrapper.find('[data-element]').exists()).toBe(false)
    expect(wrapper.find('[data-test="undo"]').attributes('disabled')).toBeDefined()
  })
})
