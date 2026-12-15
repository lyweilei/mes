/**
 * 内置函数清单（与后端 `FormulaEngine.Functions` 一致，ADR 0060 #10）：函数名与签名；
 * 说明文案在资源键 `formula.kernel.function.{名称小写}`（kernel.json）。
 */
export interface FormulaFunction {
  name: string
  signature: string
}

export const FORMULA_FUNCTIONS: readonly FormulaFunction[] = [
  { name: 'ABS', signature: 'ABS(number)' },
  { name: 'AND', signature: 'AND(condition, ...)' },
  { name: 'CEILING', signature: 'CEILING(number)' },
  { name: 'COALESCE', signature: 'COALESCE(value, value, ...)' },
  { name: 'CONCAT', signature: 'CONCAT(value, ...)' },
  { name: 'DATE', signature: 'DATE(year, month, day)' },
  { name: 'DATEADD', signature: 'DATEADD(date, amount, "day")' },
  { name: 'DATEDIFF', signature: 'DATEDIFF(start, end, "day")' },
  { name: 'DAY', signature: 'DAY(date)' },
  { name: 'FLOOR', signature: 'FLOOR(number)' },
  { name: 'IF', signature: 'IF(condition, then, else)' },
  { name: 'ISNULL', signature: 'ISNULL(value)' },
  { name: 'LEFT', signature: 'LEFT(text, count)' },
  { name: 'LEN', signature: 'LEN(text)' },
  { name: 'LOWER', signature: 'LOWER(text)' },
  { name: 'MAX', signature: 'MAX(number, ...)' },
  { name: 'MIN', signature: 'MIN(number, ...)' },
  { name: 'MONTH', signature: 'MONTH(date)' },
  { name: 'NOT', signature: 'NOT(condition)' },
  { name: 'NOW', signature: 'NOW()' },
  { name: 'OR', signature: 'OR(condition, ...)' },
  { name: 'RIGHT', signature: 'RIGHT(text, count)' },
  { name: 'ROUND', signature: 'ROUND(number, scale)' },
  { name: 'ROUNDDOWN', signature: 'ROUNDDOWN(number, scale)' },
  { name: 'ROUNDUP', signature: 'ROUNDUP(number, scale)' },
  { name: 'TODAY', signature: 'TODAY()' },
  { name: 'TRIM', signature: 'TRIM(text)' },
  { name: 'UPPER', signature: 'UPPER(text)' },
  { name: 'YEAR', signature: 'YEAR(date)' },
]

export const functionDescriptionKey = (name: string): string =>
  `formula.kernel.function.${name.toLowerCase()}`
