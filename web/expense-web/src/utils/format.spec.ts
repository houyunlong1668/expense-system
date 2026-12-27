import { describe, expect, it } from 'vitest'
import {
  calcItemTaxCents,
  calcTotalAmountText,
  calcTotalTaxText,
  claimStatusTagType,
  formatLocalDate,
  formatTaxRate,
  toDateOnly
} from './format'

describe('税额计算（与后端 decimal.Round AwayFromZero 逐行舍入口径一致）', () => {
  it('100 元 13% 税率税额为 11.50 元', () => {
    expect(calcItemTaxCents(100, 0.13)).toBe(1150)
  })

  it('200 元 9% 税率税额为 16.51 元（四舍五入到分）', () => {
    expect(calcItemTaxCents(200, 0.09)).toBe(1651)
  })

  it('3 行 100 元 13% 税额先逐行舍入再求和为 34.50 元', () => {
    const rows = [
      { amount: 100, taxRate: 0.13 },
      { amount: 100, taxRate: 0.13 },
      { amount: 100, taxRate: 0.13 }
    ]
    expect(calcTotalTaxText(rows)).toBe('34.50')
  })

  it('金额为 0 或负数时税额为 0', () => {
    expect(calcItemTaxCents(0, 0.13)).toBe(0)
    expect(calcItemTaxCents(-10, 0.13)).toBe(0)
  })

  it('含税总额按整数分累加，避免浮点误差', () => {
    expect(calcTotalAmountText([{ amount: 0.1 }, { amount: 0.2 }])).toBe('0.30')
  })
})

describe('日期与税率格式化', () => {
  it('默认开票日期取本地时区日期，不使用 UTC 导致跨日偏移', () => {
    const earlyMorning = new Date(2026, 0, 5, 1, 30, 0)
    expect(formatLocalDate(earlyMorning)).toBe('2026-01-05')
  })

  it('toDateOnly 只截取日期部分，不做时区换算', () => {
    expect(toDateOnly('2026-12-31T16:00:00Z')).toBe('2026-12-31')
    expect(toDateOnly(null)).toBe('')
  })

  it('税率按百分比展示并去掉多余的 0', () => {
    expect(formatTaxRate(0.13)).toBe('13%')
    expect(formatTaxRate(0.06)).toBe('6%')
    expect(formatTaxRate(0.055)).toBe('5.5%')
  })
})

describe('报销单状态标签类型', () => {
  it('审批中/待打款/已完成/驳回/终态分别映射到对应标签颜色', () => {
    expect(claimStatusTagType('Draft')).toBe('info')
    expect(claimStatusTagType('PendingApproval')).toBe('warning')
    expect(claimStatusTagType('PendingPayment')).toBe('primary')
    expect(claimStatusTagType('Completed')).toBe('success')
    expect(claimStatusTagType('Rejected')).toBe('danger')
    expect(claimStatusTagType('Withdrawn')).toBe('info')
    expect(claimStatusTagType('Cancelled')).toBe('info')
    expect(claimStatusTagType('AuditRejected')).toBe('danger')
  })
})
