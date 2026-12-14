import { describe, expect, it } from 'vitest'

import { createDetailRow, validateDetails } from './details'
import { readSample } from './test-samples'
import type { FormSchema, JsonValue, RecordData } from './types'
import { createFormValues, toSaveRequest } from './values'

const schema = readSample<FormSchema>('bom.form.json')
const record = readSample<RecordData>('bom.record.json')
const [detail] = schema.details!
type Row = Record<string, JsonValue>

describe('明细子表', () => {
  it('新行 id 为 null，并填入列的默认值', () => {
    expect(createDetailRow(detail!)).toEqual({ id: null, lossRate: '0', isKeyPart: false })
  })

  it('新建时没有行的子表补为空数组', () => {
    expect(createFormValues({ ...schema, mode: 'create' }).lines).toEqual([])
  })

  it('样例记录通过校验', () => {
    expect(validateDetails(schema, record.values, record.values)).toEqual([])
  })

  it('单元格错误路径带行下标与列键', () => {
    const rows = (record.values.lines as Row[]).map((row) => ({ ...row }))
    rows[0]!.qty = '0'
    rows[1]!.ext = { position_no: 'x'.repeat(31) }
    const errors = validateDetails(schema, { ...record.values, lines: rows })
    expect(errors.map((e) => [e.field, e.code])).toEqual([
      ['lines[0].qty', 'validation.min'],
      ['lines[1].ext.position_no', 'validation.max_length'],
    ])
  })

  it('行数不足 / 超出报子表级错误', () => {
    expect(validateDetails(schema, { lines: [] })).toEqual([
      {
        field: 'lines',
        code: 'validation.min_rows',
        messageKey: 'validation.min_rows',
        args: { min: 1 },
      },
    ])
    const limited: FormSchema = { ...schema, details: [{ ...detail!, maxRows: 1 }] }
    expect(validateDetails(limited, record.values).map((e) => e.code)).toEqual([
      'validation.max_rows',
    ])
  })

  it('保存请求整单提交全部行，新行 id 为 null', () => {
    const rows = [...(record.values.lines as Row[]), { ...createDetailRow(detail!), qty: '1' }]
    const request = toSaveRequest(schema, { ...record.values, lines: rows }, 5)
    const lines = request.values.lines as Row[]
    expect(lines).toHaveLength(3)
    expect(lines[2]).toEqual({ id: null, lossRate: '0', isKeyPart: false, qty: '1' })
    expect(lines[0]!.ext).toEqual({ position_no: 'R1-R4' })
  })
})
