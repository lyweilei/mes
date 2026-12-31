/**
 * 从 PDF 里数页数（预览弹窗标「共 N 页」用）：统计页面对象 `/Type /Page`（不含页面树 `/Pages`）。
 * 后端没有单独返回页数，这里只求大致准确；读不出来时返回 `null`，界面就不显示页数。
 */
export async function countPdfPages(file: Blob): Promise<number | null> {
  try {
    const text = await file.text()
    const matches = text.match(/\/Type\s*\/Page(?![A-Za-z])/g)
    return matches && matches.length > 0 ? matches.length : null
  } catch {
    return null
  }
}
