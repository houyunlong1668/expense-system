import { describe, expect, it } from 'vitest'
import { isMobileNavActive, mobileNavLabel, mobilePrimaryPaths } from './mobileNav'

describe('移动端底部导航配置', () => {
  it('员工底部导航为工作台 / 我的报销 / 新建报销三项', () => {
    expect(mobilePrimaryPaths('Employee')).toEqual(['/dashboard', '/claims/my', '/claims/create'])
  })

  it('各角色按职责提供底部主入口，未知角色回退到工作台', () => {
    expect(mobilePrimaryPaths('Finance')).toEqual(['/dashboard', '/finance/payment', '/approval/todo', '/claims/my'])
    expect(mobilePrimaryPaths('Admin')).toEqual(['/dashboard', '/stats', '/audit', '/admin/users'])
    expect(mobilePrimaryPaths('DeptManager')).toContain('/approval/todo')
    expect(mobilePrimaryPaths('Leader')).toContain('/approval/todo')
    expect(mobilePrimaryPaths(undefined)).toEqual(['/dashboard'])
    expect(mobilePrimaryPaths('Unknown')).toEqual(['/dashboard'])
  })

  it('过长菜单标题使用移动端短标签', () => {
    expect(mobileNavLabel('/finance/payment', '财务复核与打款')).toBe('财务打款')
    expect(mobileNavLabel('/admin/users', '用户管理')).toBe('用户管理')
    expect(mobileNavLabel('/unknown', '兜底标题')).toBe('兜底标题')
  })

  it('单据详情/修改页高亮「我的报销」', () => {
    expect(isMobileNavActive('/dashboard', '/dashboard')).toBe(true)
    expect(isMobileNavActive('/claims/detail/12', '/claims/my')).toBe(true)
    expect(isMobileNavActive('/claims/edit/12', '/claims/my')).toBe(true)
    expect(isMobileNavActive('/claims/detail/12', '/claims/create')).toBe(false)
  })
})
