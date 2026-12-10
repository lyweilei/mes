import { describe, expect, it } from 'vitest'

import type { CreateCustomFieldRequest, FieldDefinitionDto, IKernelClient } from './index'

/**
 * 类型契约（FE-003）：生成的类型与后端接口不符时必须编译失败。
 * 下面每个 @ts-expect-error 都断言「这种写法是类型错误」；
 * 如果哪天生成的类型放宽了（例如出现 [key: string]: any 索引签名），这一行不再报错，vue-tsc 就会失败。
 */
describe('类型契约', () => {
  it('拒绝不存在的属性、错误的枚举值与缺少的必填项', () => {
    const request: CreateCustomFieldRequest = {
      code: 'color',
      type: 'text',
      // @ts-expect-error 属性名写错（后端没有 lable）
      lable: '颜色',
    }

    // @ts-expect-error 枚举值不在后端定义的 FieldType 中
    const wrongType: CreateCustomFieldRequest = { type: 'multi_select' }

    // @ts-expect-error 缺少必填的 key / source / type
    const incomplete: FieldDefinitionDto = { label: '颜色' }

    expect([request, wrongType, incomplete]).toHaveLength(3)
  })

  it('方法签名与路由参数一致', () => {
    const call = (client: IKernelClient) => {
      // @ts-expect-error getField 需要 objectCode 与 fieldKey 两个参数
      void client.getField('material')
      // @ts-expect-error 后端没有这个接口
      void client.listMaterials()
    }

    expect(call).toBeTypeOf('function')
  })
})
