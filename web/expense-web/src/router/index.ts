import { createRouter, createWebHistory } from 'vue-router'
import { getToken } from '../utils/request'
import { useUserStore } from '../stores/user'

const businessRoles = ['Employee', 'DeptManager', 'Finance', 'Leader']
// 详情页额外允许系统管理员查看（用于全公司进度看板/稽核排查），但创建、修改等业务办理仍仅限业务角色
const claimViewRoles = [...businessRoles, 'Admin']

const routes = [
  {
    path: '/login',
    name: 'Login',
    component: () => import('../views/LoginView.vue'),
    meta: { public: true, title: '登录' }
  },
  {
    path: '/',
    component: () => import('../layout/MainLayout.vue'),
    redirect: '/dashboard',
    children: [
      {
        path: 'dashboard',
        name: 'Dashboard',
        component: () => import('../views/DashboardView.vue'),
        meta: { title: '工作台' }
      },
      {
        path: 'claims/my',
        name: 'MyClaims',
        component: () => import('../views/claims/MyClaimsView.vue'),
        meta: { title: '我的报销', roles: businessRoles }
      },
      {
        path: 'claims/create',
        name: 'ClaimCreate',
        component: () => import('../views/claims/ClaimCreateView.vue'),
        meta: { title: '新建报销', roles: businessRoles }
      },
      {
        path: 'claims/detail/:id',
        name: 'ClaimDetail',
        component: () => import('../views/claims/ClaimDetailView.vue'),
        meta: { title: '报销详情', roles: claimViewRoles }
      },
      {
        path: 'claims/edit/:id',
        name: 'ClaimEdit',
        component: () => import('../views/claims/ClaimEditView.vue'),
        meta: { title: '修改报销单', roles: businessRoles }
      },
      {
        path: 'approval/todo',
        name: 'ApprovalTodo',
        component: () => import('../views/approval/ApprovalTodoView.vue'),
        meta: { title: '审批待办', roles: ['DeptManager', 'Finance', 'Leader'] }
      },
      {
        path: 'approval/history',
        name: 'ApprovalHistory',
        component: () => import('../views/approval/ApprovalHistoryView.vue'),
        meta: { title: '审批历史记录', roles: ['DeptManager', 'Finance', 'Leader'] }
      },
      {
        path: 'finance/payment',
        name: 'FinancePayment',
        component: () => import('../views/finance/FinancePaymentView.vue'),
        meta: { title: '财务复核与打款', roles: ['Finance'] }
      },
      {
        path: 'stats',
        name: 'Stats',
        component: () => import('../views/StatsView.vue'),
        meta: { title: '统计报表分析', roles: ['Finance', 'Leader', 'Admin'] }
      },
      {
        path: 'audit',
        name: 'Audit',
        component: () => import('../views/audit/AuditView.vue'),
        meta: { title: '事后稽核', roles: ['Admin', 'Finance'] }
      },
      {
        path: 'admin/rules',
        name: 'AdminRules',
        component: () => import('../views/admin/ApprovalRulesView.vue'),
        meta: { title: '审批规则配置', roles: ['Admin'] }
      },
      {
        path: 'admin/users',
        name: 'AdminUsers',
        component: () => import('../views/admin/UsersView.vue'),
        meta: { title: '用户管理', roles: ['Admin'] }
      },
      {
        path: 'admin/categories',
        name: 'AdminCategories',
        component: () => import('../views/admin/CategoriesView.vue'),
        meta: { title: '费用科目管理', roles: ['Admin'] }
      },
      {
        path: 'admin/budgets',
        name: 'AdminBudgets',
        component: () => import('../views/admin/BudgetManagementView.vue'),
        meta: {
          title: '部门预算管理',
          roles: ['Admin', 'Finance']
        }
      }
    ]
  },
  { path: '/:pathMatch(.*)*', redirect: '/dashboard' }
]

const router = createRouter({
  history: createWebHistory(),
  routes
})

router.beforeEach(async (to) => {
  const token = getToken()
  if (to.meta.public) {
    if (token && to.path === '/login') return '/dashboard'
    return true
  }
  if (!token) {
    return { path: '/login', query: { redirect: to.fullPath } }
  }

  const store = useUserStore()
  if (!store.userInfo) {
    try {
      await store.fetchMe()
    } catch {
      store.logout()
      return '/login'
    }
  }

  const roles = to.meta.roles as string[] | undefined
  if (roles && store.userInfo && !roles.includes(store.userInfo.role)) {
    return '/dashboard'
  }
  return true
})

export default router
