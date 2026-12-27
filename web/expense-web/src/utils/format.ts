// 金额与日期格式化工具（与后端 Decimal 计算口径严格对齐）

/** 本地时区的 yyyy-MM-dd（避免 toISOString 用 UTC 导致早 8 点前默认日期变成昨天） */
export function formatLocalDate(d: Date = new Date()): string {
  const y = d.getFullYear()
  const m = String(d.getMonth() + 1).padStart(2, '0')
  const day = String(d.getDate()).padStart(2, '0')
  return `${y}-${m}-${day}`
}

/** 从 ISO 字符串中提取日期部分 yyyy-MM-dd，不做时区换算，避免日期偏移 */
export function toDateOnly(value?: string | null): string {
  return value ? value.slice(0, 10) : ''
}

/** 单行税额（单位：分，整数）：含税金额(分) - 含税金额(分)/(1+税率)，四舍五入到分 */
export function calcItemTaxCents(amount: number, taxRate: number): number {
  if (!amount || amount <= 0) return 0
  const cents = Math.round(amount * 100)
  return Math.round(cents - cents / (1 + taxRate) + 1e-7)
}

/** 单行税额显示文本：两位小数 */
export function formatItemTax(amount: number, taxRate: number): string {
  return (calcItemTaxCents(amount, taxRate) / 100).toFixed(2)
}

/** 税额合计文本：先逐行舍入到分（整数分累加）再换算成元，与后端 TotalTaxAmount 完全一致 */
export function calcTotalTaxText(rows: Array<{ amount: number; taxRate: number }>): string {
  const totalCents = rows.reduce((sum, r) => sum + calcItemTaxCents(r.amount || 0, r.taxRate || 0), 0)
  return (totalCents / 100).toFixed(2)
}

/** 含税总额文本：以整数分累加避免浮点累加误差 */
export function calcTotalAmountText(rows: Array<{ amount: number }>): string {
  const totalCents = rows.reduce((sum, r) => sum + Math.round((r.amount || 0) * 100), 0)
  return (totalCents / 100).toFixed(2)
}

export function formatTaxRate(rate: number): string {
  return `${Number((rate * 100).toFixed(2))}%`
}

/** 报销单状态对应的 Element Plus el-tag 类型（移动卡片与列表共用） */
export function claimStatusTagType(status: string): 'info' | 'warning' | 'primary' | 'success' | 'danger' {
  switch (status) {
    case 'PendingApproval':
      return 'warning'
    case 'PendingPayment':
      return 'primary'
    case 'Completed':
      return 'success'
    case 'Rejected':
    case 'AuditRejected':
      return 'danger'
    default:
      return 'info'
  }
}

export function formatDateTime(value?: string | null): string {
  if (!value) return '-'
  return new Date(value).toLocaleString('zh-CN', { hour12: false })
}

/** 相对时间：刚刚 / x 分钟前 / x 小时前 / x 天前，用于看板与通知的实时动态展示 */
export function formatRelativeTime(value?: string | null): string {
  if (!value) return '-'
  const time = new Date(value).getTime()
  if (Number.isNaN(time)) return '-'
  const diffSeconds = Math.max(0, Math.floor((Date.now() - time) / 1000))
  if (diffSeconds < 60) return '刚刚'
  const diffMinutes = Math.floor(diffSeconds / 60)
  if (diffMinutes < 60) return `${diffMinutes} 分钟前`
  const diffHours = Math.floor(diffMinutes / 60)
  if (diffHours < 24) return `${diffHours} 小时前`
  const diffDays = Math.floor(diffHours / 24)
  if (diffDays < 30) return `${diffDays} 天前`
  return new Date(value).toLocaleDateString('zh-CN')
}
