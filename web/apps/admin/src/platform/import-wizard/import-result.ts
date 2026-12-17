import type { JobTaskDto } from '@mes/api-client'

/** 导入任务的结果摘要（后端 ImportResultDto，随任务 result 字段下发，不在 OpenAPI 中） */
export interface ImportResultDto {
  objectCode: string
  /** partial / all */
  mode: string
  /** 试导入：只校验不落库 */
  dryRun: boolean
  total: number
  /** 通过校验（试导入）或成功落库的行数 */
  succeeded: number
  failed: number
  committed: boolean
}

export type ImportMode = 'partial' | 'all'

/** 解析导入任务结果摘要（任务中心 result 字段的 JSON）；缺失或格式不对返回 null */
export function parseImportResult(job: Pick<JobTaskDto, 'result'>): ImportResultDto | null {
  if (!job.result) {
    return null
  }
  try {
    const value = JSON.parse(job.result) as Partial<ImportResultDto>
    if (typeof value.total !== 'number' || typeof value.succeeded !== 'number') {
      return null
    }
    return {
      objectCode: value.objectCode ?? '',
      mode: value.mode ?? 'partial',
      dryRun: value.dryRun ?? false,
      total: value.total,
      succeeded: value.succeeded,
      failed: value.failed ?? 0,
      committed: value.committed ?? false,
    }
  } catch {
    return null
  }
}

/** 试导入通过后才允许正式导入：整批模式要求没有失败行，部分模式至少有一行通过 */
export function canCommit(result: ImportResultDto, mode: ImportMode): boolean {
  return mode === 'all' ? result.failed === 0 && result.total > 0 : result.succeeded > 0
}

export const isFinished = (job: Pick<JobTaskDto, 'status'>): boolean =>
  job.status === 'succeeded' || job.status === 'failed' || job.status === 'cancelled'
