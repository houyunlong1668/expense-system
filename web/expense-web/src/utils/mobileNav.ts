/**
 * 移动端底部导航配置：
 * 按角色挑选最常用的 3~4 个入口固定在底部；其余菜单通过「更多」打开完整侧边菜单抽屉。
 */
export const MOBILE_PRIMARY_PATHS: Record<string, string[]> = {
  Employee: ['/dashboard', '/claims/my', '/claims/create'],
  DeptManager: ['/dashboard', '/approval/todo', '/claims/my', '/claims/create'],
  Finance: ['/dashboard', '/finance/payment', '/approval/todo', '/claims/my'],
  Leader: ['/dashboard', '/approval/todo', '/claims/my', '/claims/create'],
  Admin: ['/dashboard', '/stats', '/audit', '/admin/users']
}

export const MOBILE_SHORT_LABELS: Record<string, string> = {
  '/dashboard': '工作台',
  '/claims/my': '我的报销',
  '/claims/create': '新建报销',
  '/approval/todo': '审批待办',
  '/approval/history': '审批历史',
  '/finance/payment': '财务打款',
  '/stats': '统计报表',
  '/audit': '事后稽核',
  '/admin/budgets': '部门预算',
  '/admin/rules': '审批规则',
  '/admin/users': '用户管理',
  '/admin/categories': '费用科目'
}

export function mobilePrimaryPaths(role?: string | null): string[] {
  return (role && MOBILE_PRIMARY_PATHS[role]) || ['/dashboard']
}

export function mobileNavLabel(path: string, fallback: string): string {
  return MOBILE_SHORT_LABELS[path] || fallback
}

/** 底部导航高亮：单据详情/修改页归到「我的报销」 */
export function isMobileNavActive(currentPath: string, navPath: string): boolean {
  if (currentPath === navPath) return true
  if (navPath === '/claims/my' && /^\/claims\/(detail|edit)\//.test(currentPath)) return true
  return false
}
