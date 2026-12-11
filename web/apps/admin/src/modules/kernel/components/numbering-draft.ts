import type { SaveNumberingRuleRequest, SegmentDto } from '@mes/api-client'
import type { FieldError } from '@mes/shared'

/** 与后端 `NumberFormat` 一致的上限 */
export const MAX_SEGMENTS = 8
export const MAX_PREFIX_LENGTH = 20
export const MAX_SERIAL_LENGTH = 12

export const SEGMENT_KINDS = ['prefix', 'date', 'category', 'serial'] as const
export type SegmentKind = (typeof SEGMENT_KINDS)[number]
export const NUMBERING_MODES = ['auto', 'auto_editable', 'manual'] as const
export const DATE_FORMATS = ['year', 'year_month', 'year_month_day'] as const
export const RESET_PERIODS = ['never', 'daily', 'monthly', 'yearly'] as const

const PREFIX_PATTERN = /^[A-Za-z0-9\-_./]+$/

/** 新增分段的初始值 */
export function emptySegment(kind: SegmentKind, categoryKeys: readonly string[] = []): SegmentDto {
  switch (kind) {
    case 'prefix':
      return { kind, text: '' }
    case 'date':
      return { kind, dateFormat: 'year_month_day' }
    case 'category':
      return { kind, categoryKey: categoryKeys[0] ?? null }
    case 'serial':
      return { kind, length: 4, start: 1, reset: 'never' }
  }
}

/** 草稿 → 保存请求：只带该类型用到的属性，空白前缀不裁剪（含空格会被后端拒绝，让用户看到） */
export function toSaveRequest(
  mode: string,
  segments: readonly SegmentDto[],
  version: number | null | undefined,
): SaveNumberingRuleRequest {
  return { mode, segments: segments.map(cleanSegment), version: version ?? null }
}

export function cleanSegment(segment: SegmentDto): SegmentDto {
  switch (segment.kind) {
    case 'prefix':
      return { kind: 'prefix', text: segment.text ?? '' }
    case 'date':
      return { kind: 'date', dateFormat: segment.dateFormat ?? null }
    case 'category':
      return { kind: 'category', categoryKey: segment.categoryKey ?? null }
    default:
      return {
        kind: segment.kind,
        length: segment.length ?? null,
        start: segment.start ?? null,
        reset: segment.reset ?? 'never',
      }
  }
}

function error(field: string, key: string, args?: Record<string, number>): FieldError {
  return { field, code: key, messageKey: key, ...(args ? { args } : {}) }
}

/** 提交前的本地校验，规则与路径同后端 `NumberFormat.Validate` */
export function validateSegments(
  segments: readonly SegmentDto[],
  categoryKeys: readonly string[],
): FieldError[] {
  if (segments.length === 0) {
    return [error('segments', 'validation.required')]
  }
  if (segments.length > MAX_SEGMENTS) {
    return [error('segments', 'validation.max', { max: MAX_SEGMENTS })]
  }
  const errors: FieldError[] = []
  segments.forEach((segment, index) => {
    const path = `segments[${index}]`
    if (segment.kind === 'prefix') {
      const text = segment.text ?? ''
      if (text === '') {
        errors.push(error(`${path}.text`, 'validation.required'))
      } else if (text.length > MAX_PREFIX_LENGTH || !PREFIX_PATTERN.test(text)) {
        errors.push(error(`${path}.text`, 'validation.pattern'))
      }
    } else if (segment.kind === 'date') {
      if (!segment.dateFormat) {
        errors.push(error(`${path}.dateFormat`, 'validation.required'))
      }
    } else if (segment.kind === 'category') {
      if (!segment.categoryKey || !categoryKeys.includes(segment.categoryKey)) {
        errors.push(error(`${path}.categoryKey`, 'validation.pattern'))
      }
    } else {
      const length = segment.length
      if (length === null || length === undefined || length < 1) {
        errors.push(error(`${path}.length`, 'validation.min', { min: 1 }))
      } else if (length > MAX_SERIAL_LENGTH) {
        errors.push(error(`${path}.length`, 'validation.max', { max: MAX_SERIAL_LENGTH }))
      } else if (segment.start !== null && segment.start !== undefined) {
        const max = 10 ** length - 1
        if (segment.start < 0) {
          errors.push(error(`${path}.start`, 'validation.min', { min: 0 }))
        } else if (segment.start > max) {
          errors.push(error(`${path}.start`, 'validation.max', { max }))
        }
      }
    }
  })
  if (segments.filter((s) => s.kind === 'serial').length !== 1) {
    errors.push(error('segments', 'validation.pattern'))
  }
  return errors
}

/** 把分段向上 / 下移动一位，越界时原样返回 */
export function moveSegment(
  segments: readonly SegmentDto[],
  index: number,
  offset: -1 | 1,
): SegmentDto[] {
  const target = index + offset
  const copy = [...segments]
  if (target < 0 || target >= copy.length) {
    return copy
  }
  const [item] = copy.splice(index, 1)
  copy.splice(target, 0, item!)
  return copy
}
