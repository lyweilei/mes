// 仅供测试：读取 docs/contracts/samples 下的契约样例（与后端契约测试共用同一批文件）
import { readFileSync, readdirSync } from 'node:fs'
import { join } from 'node:path'

export const SAMPLES_DIR = join(import.meta.dirname, '../../../../../docs/contracts/samples')

export function listSampleFiles(): string[] {
  return readdirSync(SAMPLES_DIR).filter((f) => f.endsWith('.json'))
}

export function readSample<T>(fileName: string): T {
  return JSON.parse(readFileSync(join(SAMPLES_DIR, fileName), 'utf8')) as T
}
