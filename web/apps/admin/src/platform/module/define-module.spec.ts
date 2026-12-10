import { describe, expect, it } from 'vitest'

import { createPageRegistry, defineModule } from './define-module'

const loader = () => Promise.resolve({ default: {} })

describe('defineModule', () => {
  it('接受符合 <模块>.<对象>.<页面> 的页面 key', () => {
    const mod = defineModule({ code: 'basedata', pages: { 'basedata.material.list': loader } })
    expect(mod.code).toBe('basedata')
  })

  it.each(['material.list', 'kernel.material.list', 'basedata.Material.list', 'basedata.x'])(
    '拒绝不合规的页面 key：%s',
    (key) => {
      expect(() => defineModule({ code: 'basedata', pages: { [key]: loader } })).toThrow(
        /Invalid page key/,
      )
    },
  )

  it('拒绝不合规的模块编码', () => {
    expect(() => defineModule({ code: 'BaseData', pages: {} })).toThrow(/Invalid module code/)
  })
})

describe('createPageRegistry', () => {
  it('汇总各模块页面', () => {
    const registry = createPageRegistry([
      defineModule({ code: 'kernel', pages: { 'kernel.field.list': loader } }),
      defineModule({ code: 'basedata', pages: { 'basedata.material.list': loader } }),
    ])
    expect([...registry.keys()]).toEqual(['kernel.field.list', 'basedata.material.list'])
  })

  it('模块编码重复时报错', () => {
    const mod = defineModule({ code: 'kernel', pages: {} })
    expect(() => createPageRegistry([mod, mod])).toThrow(/Duplicate module code/)
  })
})
