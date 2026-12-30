<script setup lang="ts">
import { computed, onMounted, onUnmounted, ref, watch } from 'vue'
import { useRoute, useRouter } from 'vue-router'
import { ElMessage } from 'element-plus'
import { useUserStore } from '../stores/user'
import request from '../utils/request'
import { subscribeRealtime } from '../utils/realtime'
import { formatDateTime } from '../utils/format'
import { isMobileNavActive, mobileNavLabel, mobilePrimaryPaths } from '../utils/mobileNav'
import type { AppNotification, NotificationListResult } from '../types/api'

const route = useRoute()
const router = useRouter()
const userStore = useUserStore()

interface MenuItem {
  path: string
  title: string
  icon: string
  roles?: string[]
  group: string
}

const menus: MenuItem[] = [
  { path: '/dashboard', title: '工作台', icon: 'Odometer', group: '日常办公' },
  { path: '/claims/my', title: '我的报销', icon: 'Document', roles: ['Employee', 'DeptManager', 'Finance', 'Leader'], group: '日常办公' },
  { path: '/claims/create', title: '新建报销', icon: 'CirclePlus', roles: ['Employee', 'DeptManager', 'Finance', 'Leader'], group: '日常办公' },
  { path: '/approval/todo', title: '审批待办', icon: 'Stamp', roles: ['DeptManager', 'Finance', 'Leader'], group: '日常办公' },
  { path: '/approval/history', title: '审批历史记录', icon: 'Clock', roles: ['DeptManager', 'Finance', 'Leader'], group: '日常办公' },
  { path: '/finance/payment', title: '财务复核与打款', icon: 'Money', roles: ['Finance'], group: '财务与数据' },
  { path: '/stats', title: '统计报表分析', icon: 'TrendCharts', roles: ['Finance', 'Leader', 'Admin'], group: '财务与数据' },
  { path: '/audit', title: '事后稽核', icon: 'Stamp', roles: ['Admin', 'Finance'], group: '财务与数据' },
  { path: '/admin/budgets', title: '部门预算管理', icon: 'Coin', roles: ['Admin', 'Finance'], group: '财务与数据' },
  { path: '/admin/rules', title: '审批规则配置', icon: 'SetUp', roles: ['Admin'], group: '系统配置' },
  { path: '/admin/users', title: '用户管理', icon: 'User', roles: ['Admin'], group: '系统配置' },
  { path: '/admin/categories', title: '费用科目管理', icon: 'CollectionTag', roles: ['Admin'], group: '系统配置' }
]

const visibleMenus = computed(() =>
  menus.filter((m) => !m.roles || (userStore.userInfo && m.roles.includes(userStore.userInfo.role)))
)

const menuGroups = computed(() =>
  ['日常办公', '财务与数据', '系统配置']
    .map((label) => ({ label, items: visibleMenus.value.filter((m) => m.group === label) }))
    .filter((group) => group.items.length > 0)
)

const pageTitle = computed(() => (route.meta.title as string) || '')

// ---------- 响应式侧边栏 / 移动端底部导航 ----------
const isMobile = ref(window.innerWidth <= 992)
const viewportWidth = ref(window.innerWidth)
const sidebarOpen = ref(false)
const notifWidth = computed(() => (isMobile.value ? Math.max(264, viewportWidth.value - 32) : 400))

// 移动端底部导航：按角色取最常用的 3~4 个菜单；其余菜单收入「更多」抽屉
const mobilePrimaryMenus = computed(() => {
  const paths = mobilePrimaryPaths(userStore.userInfo?.role)
  return paths
    .map((p) => visibleMenus.value.find((m) => m.path === p))
    .filter((m): m is MenuItem => Boolean(m))
})
const hasMoreMenus = computed(() => visibleMenus.value.length > mobilePrimaryMenus.value.length)
const isMoreActive = computed(
  () => hasMoreMenus.value && !mobilePrimaryMenus.value.some((m) => isMobileNavActive(route.path, m.path))
)
function mobileLabel(item: MenuItem): string {
  return mobileNavLabel(item.path, item.title)
}
function openSidebar() {
  sidebarOpen.value = true
}

function syncViewport() {
  viewportWidth.value = window.innerWidth
  const mobile = window.innerWidth <= 992
  if (mobile !== isMobile.value) {
    isMobile.value = mobile
    if (!mobile) {
      sidebarOpen.value = false
      updateKeyboardState(false)
    }
  }
}

// ---------- 移动端软键盘适配 ----------
// 输入法弹起时：隐藏悬浮底部导航（否则会随视口缩小上浮遮挡内容），并把聚焦的输入框滚入可视区
const keyboardOpen = ref(false)
let focusOutTimer: ReturnType<typeof setTimeout> | null = null

function isEditableElement(el: Element | null): el is HTMLElement {
  if (!el || !(el instanceof HTMLElement)) return false
  if (el.tagName === 'TEXTAREA') return true
  if (el.tagName === 'INPUT') {
    const type = ((el as HTMLInputElement).type || 'text').toLowerCase()
    return !['button', 'submit', 'reset', 'checkbox', 'radio', 'file', 'image', 'range', 'color', 'hidden'].includes(type)
  }
  return el.isContentEditable === true
}

function updateKeyboardState(open: boolean) {
  if (keyboardOpen.value === open) return
  keyboardOpen.value = open
  document.documentElement.classList.toggle('keyboard-open', open)
}

function handleFocusIn(event: FocusEvent) {
  if (!isMobile.value) return
  if (focusOutTimer) {
    clearTimeout(focusOutTimer)
    focusOutTimer = null
  }
  if (!isEditableElement(event.target as Element)) return
  updateKeyboardState(true)
  // 等软键盘动画结束后把输入框滚动到可视区域中间，避免被键盘或底部栏遮挡
  window.setTimeout(() => {
    const active = document.activeElement
    if (isEditableElement(active)) {
      active.scrollIntoView({ block: 'center', behavior: 'smooth' })
    }
  }, 300)
}

function handleFocusOut() {
  if (!isMobile.value) return
  // 焦点可能在多个输入框之间切换，延迟判断是否真正离开输入状态
  if (focusOutTimer) clearTimeout(focusOutTimer)
  focusOutTimer = window.setTimeout(() => {
    if (!isEditableElement(document.activeElement)) {
      updateKeyboardState(false)
    }
  }, 150)
}

// iOS Safari 等浏览器在软键盘弹起时仅缩小 visualViewport，用高度差兜底判断键盘状态
function handleVisualViewportResize() {
  if (!isMobile.value || !window.visualViewport) return
  const gap = window.innerHeight - window.visualViewport.height
  if (gap > 120) {
    updateKeyboardState(true)
  } else if (gap < 60 && !isEditableElement(document.activeElement)) {
    updateKeyboardState(false)
  }
}

function closeSidebar() {
  sidebarOpen.value = false
}

function handleKeydown(event: KeyboardEvent) {
  if (event.key === 'Escape') closeSidebar()
}

watch(
  () => route.path,
  () => {
    closeSidebar()
  }
)

// ---------- 站内消息铃铛 ----------
const notifications = ref<AppNotification[]>([])
const unreadCount = ref(0)
const notifPopover = ref(false)
const notifLoading = ref(false)
let pollTimer: ReturnType<typeof setInterval> | null = null
let unsubscribeRealtime: (() => void) | null = null

async function fetchNotifications(showError = false) {
  try {
    const res = await request.get('/notifications/my')
    const data = (res.data as { data: NotificationListResult }).data
    notifications.value = data.items
    unreadCount.value = data.unreadCount
  } catch {
    if (showError) ElMessage.error('获取站内消息失败')
  }
}

async function handleNotificationClick(item: AppNotification) {
  try {
    if (!item.isRead) {
      await request.post(`/notifications/${item.id}/read`)
      item.isRead = true
      unreadCount.value = Math.max(0, unreadCount.value - 1)
    }
  } catch {
    // 标记失败不阻塞跳转
  }
  notifPopover.value = false
  if (item.relatedClaimId) {
    router.push(`/claims/detail/${item.relatedClaimId}`)
  }
}

async function markAllRead() {
  notifLoading.value = true
  try {
    await request.post('/notifications/read-all')
    notifications.value.forEach((n) => (n.isRead = true))
    unreadCount.value = 0
    ElMessage.success('全部消息已标记为已读')
  } catch {
    // 拦截器已提示
  } finally {
    notifLoading.value = false
  }
}

onMounted(() => {
  syncViewport()
  window.addEventListener('resize', syncViewport)
  window.addEventListener('keydown', handleKeydown)
  document.addEventListener('focusin', handleFocusIn, true)
  document.addEventListener('focusout', handleFocusOut, true)
  window.visualViewport?.addEventListener('resize', handleVisualViewportResize)
  fetchNotifications()
  // 30 秒兜底轮询 + SSE 实时刷新（审批/打款/退回/已读等操作后立即更新铃铛）
  pollTimer = setInterval(() => fetchNotifications(), 30000)
  unsubscribeRealtime = subscribeRealtime(() => {
    fetchNotifications()
  })
})

onUnmounted(() => {
  window.removeEventListener('resize', syncViewport)
  window.removeEventListener('keydown', handleKeydown)
  document.removeEventListener('focusin', handleFocusIn, true)
  document.removeEventListener('focusout', handleFocusOut, true)
  window.visualViewport?.removeEventListener('resize', handleVisualViewportResize)
  document.documentElement.classList.remove('keyboard-open')
  if (focusOutTimer) clearTimeout(focusOutTimer)
  if (pollTimer) clearInterval(pollTimer)
  unsubscribeRealtime?.()
})

function handleLogout() {
  userStore.logout()
  router.push('/login')
}
</script>

<template>
  <el-container class="app-shell" :class="{ 'keyboard-open': keyboardOpen }">
    <div v-if="isMobile && sidebarOpen" class="sidebar-mask" aria-hidden="true" @click="closeSidebar"></div>

    <el-aside
      id="app-sidebar"
      width="236px"
      class="sidebar"
      :class="{ 'is-open': sidebarOpen }"
      :aria-hidden="isMobile && !sidebarOpen ? 'true' : undefined"
    >
      <div class="logo">
        <div class="logo-badge">
          <el-icon size="20"><Wallet /></el-icon>
        </div>
        <div class="logo-text">
          <span class="logo-title">财务报销管理系统</span>
          <span class="logo-sub">EXPENSE WORKFLOW</span>
        </div>
        <button v-if="isMobile" type="button" class="sidebar-close" aria-label="关闭导航菜单" @click="closeSidebar">
          <el-icon :size="18"><Close /></el-icon>
        </button>
      </div>

      <nav class="menu-scroll" aria-label="主导航">
        <el-menu
          :default-active="route.path"
          router
          class="side-menu"
          background-color="transparent"
          text-color="#475569"
          active-text-color="#1d4ed8"
          @select="closeSidebar"
        >
          <template v-for="group in menuGroups" :key="group.label">
            <div class="menu-group-title">{{ group.label }}</div>
            <el-menu-item v-for="item in group.items" :key="item.path" :index="item.path">
              <el-icon class="menu-icon"><component :is="item.icon" /></el-icon>
              <span class="menu-label">{{ item.title }}</span>
            </el-menu-item>
          </template>
        </el-menu>
      </nav>
    </el-aside>

    <el-container class="content-shell">
      <el-header class="header">
        <div class="header-left">
          <div class="header-title">{{ pageTitle }}</div>
        </div>

        <div class="header-right" v-if="userStore.userInfo">
          <el-popover
            v-model:visible="notifPopover"
            placement="bottom-end"
            :width="notifWidth"
            popper-class="notif-popper"
            trigger="click"
            @show="fetchNotifications()"
          >
            <template #reference>
              <el-badge :value="unreadCount" :hidden="unreadCount === 0" :max="99" class="notif-badge">
                <el-icon :size="22" class="bell-icon"><Bell /></el-icon>
              </el-badge>
            </template>
            <div>
              <div style="display: flex; justify-content: space-between; align-items: center; margin-bottom: 8px">
                <b>站内消息（未读 {{ unreadCount }}）</b>
                <el-button link type="primary" size="small" :loading="notifLoading" :disabled="unreadCount === 0" @click="markAllRead">
                  全部已读
                </el-button>
              </div>
              <el-divider style="margin: 8px 0" />
              <div style="max-height: 360px; overflow-y: auto">
                <div
                  v-for="n in notifications"
                  :key="n.id"
                  class="notif-item"
                  :class="{ unread: !n.isRead }"
                  @click="handleNotificationClick(n)"
                >
                  <div class="notif-title-row">
                    <span class="dot" v-if="!n.isRead"></span>
                    <span class="notif-title">{{ n.title }}</span>
                    <span class="notif-time">{{ formatDateTime(n.createdAt) }}</span>
                  </div>
                  <div class="notif-content">{{ n.content }}</div>
                </div>
                <el-empty v-if="notifications.length === 0" :image-size="60" description="暂无站内消息" />
              </div>
            </div>
          </el-popover>

          <el-tag class="role-tag" size="small" type="primary" effect="plain">{{ userStore.userInfo.roleLabel }}</el-tag>
          <span class="user-text">{{ userStore.userInfo.departmentName }} · {{ userStore.userInfo.realName }}</span>
          <el-button class="logout-btn" link type="danger" @click="handleLogout">退出登录</el-button>
        </div>
      </el-header>
      <el-main class="main-content">
        <router-view />
      </el-main>
    </el-container>

    <!-- 移动端底部导航栏：替代左侧菜单；「更多」打开完整菜单抽屉 -->
    <nav v-if="isMobile" class="bottom-nav" aria-label="底部导航">
      <router-link
        v-for="item in mobilePrimaryMenus"
        :key="item.path"
        :to="item.path"
        class="bottom-nav-item"
        :class="{ active: isMobileNavActive(route.path, item.path) }"
        :aria-current="isMobileNavActive(route.path, item.path) ? 'page' : undefined"
      >
        <el-icon :size="24"><component :is="item.icon" /></el-icon>
        <span>{{ mobileLabel(item) }}</span>
      </router-link>
      <button
        v-if="hasMoreMenus"
        type="button"
        class="bottom-nav-item bottom-nav-more"
        :class="{ active: isMoreActive || sidebarOpen }"
        :aria-expanded="sidebarOpen"
        aria-controls="app-sidebar"
        @click="openSidebar"
      >
        <el-icon :size="24"><Menu /></el-icon>
        <span>更多</span>
      </button>
    </nav>
  </el-container>
</template>

<style scoped>
.app-shell {
  height: 100vh;
  height: 100dvh;
  overflow: hidden;
}

.content-shell {
  min-width: 0;
}

/* ---------- 企业蓝白配色侧边栏 ---------- */
.sidebar {
  display: flex;
  flex-direction: column;
  height: 100vh;
  height: 100dvh;
  overflow: hidden;
  color: #334155;
  background: #ffffff;
  border-right: 1px solid #e2e8f0;
  flex-shrink: 0;
  z-index: 2001;
}

.logo {
  display: flex;
  align-items: center;
  gap: 10px;
  height: 64px;
  padding: 0 16px 0 18px;
  border-bottom: 1px solid #eef2f7;
  flex-shrink: 0;
}

.logo-badge {
  width: 36px;
  height: 36px;
  border-radius: 8px;
  display: flex;
  align-items: center;
  justify-content: center;
  color: #ffffff;
  background: #1d4ed8;
  flex-shrink: 0;
}

.logo-text {
  display: flex;
  flex-direction: column;
  gap: 2px;
  min-width: 0;
}

.logo-title {
  font-size: 15px;
  font-weight: 700;
  letter-spacing: 0.2px;
  color: #0f172a;
  line-height: 1.3;
  white-space: nowrap;
}

.logo-sub {
  font-size: 9.5px;
  font-weight: 600;
  letter-spacing: 1.2px;
  color: #94a3b8;
  white-space: nowrap;
}

.sidebar-close {
  display: inline-flex;
  align-items: center;
  justify-content: center;
  width: 32px;
  height: 32px;
  margin-left: auto;
  padding: 0;
  border: none;
  border-radius: 6px;
  background: #f1f5f9;
  color: #475569;
  cursor: pointer;
  flex-shrink: 0;
  transition: background-color 0.18s ease, color 0.18s ease;
}

.sidebar-close:hover {
  background: #e2e8f0;
  color: #0f172a;
}

.menu-scroll {
  flex: 1;
  overflow-y: auto;
  overscroll-behavior: contain;
  padding: 8px 0 12px;
}

.menu-scroll::-webkit-scrollbar {
  width: 4px;
}

.menu-scroll::-webkit-scrollbar-thumb {
  background: #cbd5e1;
  border-radius: 4px;
}

.side-menu {
  border-right: none;
  padding: 0 10px;
  --el-menu-item-height: 42px;
  --el-menu-bg-color: transparent;
  --el-menu-hover-bg-color: #f8fafc;
}

.menu-group-title {
  padding: 14px 12px 6px;
  font-size: 11px;
  font-weight: 600;
  letter-spacing: 0.6px;
  color: #94a3b8;
  user-select: none;
}

.side-menu :deep(.menu-group-title:first-child) {
  padding-top: 8px;
}

.side-menu :deep(.el-menu-item) {
  height: 42px;
  line-height: 42px;
  margin: 2px 0;
  padding: 0 12px !important;
  border-radius: 8px;
  color: #475569;
  font-size: 14px;
  position: relative;
  transition: background-color 0.18s ease, color 0.18s ease;
}

.side-menu :deep(.el-menu-item .el-icon) {
  color: #64748b;
  font-size: 17px;
  margin-right: 10px;
  transition: color 0.18s ease;
}

.side-menu :deep(.el-menu-item:hover) {
  background: #f8fafc !important;
  color: #0f172a;
}

.side-menu :deep(.el-menu-item:hover .el-icon) {
  color: #334155;
}

.side-menu :deep(.el-menu-item.is-active) {
  color: #1d4ed8;
  font-weight: 600;
  background: #eff6ff !important;
}

.side-menu :deep(.el-menu-item.is-active::before) {
  content: '';
  position: absolute;
  left: 0;
  top: 9px;
  bottom: 9px;
  width: 3px;
  border-radius: 0 3px 3px 0;
  background: #1d4ed8;
}

.side-menu :deep(.el-menu-item.is-active .el-icon) {
  color: #1d4ed8;
}

.menu-label {
  overflow: hidden;
  text-overflow: ellipsis;
  white-space: nowrap;
}

/* ---------- 顶栏与内容区 ---------- */
.header {
  height: 60px;
  padding: 0 24px;
  background: #ffffff;
  border-bottom: 1px solid #e5e7eb;
  display: flex;
  align-items: center;
  justify-content: space-between;
  gap: 12px;
  flex-shrink: 0;
  box-shadow: none;
}

.header-left {
  display: flex;
  align-items: center;
  gap: 10px;
  min-width: 0;
  flex: 1;
}

.header-title {
  position: relative;
  padding-left: 12px;
  font-size: 18px;
  font-weight: 600;
  color: #0f172a;
  min-width: 0;
  overflow: hidden;
  text-overflow: ellipsis;
  white-space: nowrap;
}

.header-title::before {
  content: '';
  position: absolute;
  left: 0;
  top: 50%;
  width: 3px;
  height: 16px;
  border-radius: 2px;
  background: #1d4ed8;
  transform: translateY(-50%);
}

.sidebar-close:focus-visible {
  outline: 2px solid #93c5fd;
  outline-offset: 2px;
}

.header-right {
  display: flex;
  align-items: center;
  gap: 14px;
  flex-shrink: 0;
}

.bell-icon {
  cursor: pointer;
  color: #64748b;
  vertical-align: middle;
}

.bell-icon:hover {
  color: #1d4ed8;
}

.user-text {
  color: #475569;
  font-size: 14px;
  white-space: nowrap;
}

.logout-btn {
  font-size: 13.5px;
  color: #64748b !important;
}

.logout-btn:hover {
  color: #dc2626 !important;
}

.main-content {
  padding: 20px 24px;
  background: #f4f6fa;
  overflow-y: auto;
  min-width: 0;
}

.sidebar-mask {
  display: none;
}

.notif-item {
  padding: 10px 8px;
  border-radius: 4px;
  cursor: pointer;
  border-bottom: 1px solid #f2f3f5;
}

.notif-item:hover {
  background-color: #f5f7fa;
}

.notif-item.unread {
  background-color: #f0f7ff;
}

.notif-title-row {
  display: flex;
  align-items: center;
  gap: 6px;
  margin-bottom: 4px;
}

.dot {
  width: 7px;
  height: 7px;
  border-radius: 50%;
  background-color: #f56c6c;
  flex-shrink: 0;
}

.notif-title {
  font-weight: 600;
  font-size: 13px;
  color: #303133;
  flex: 1;
}

.notif-time {
  font-size: 11px;
  color: #909399;
}

.notif-content {
  font-size: 12px;
  color: #606266;
  line-height: 1.5;
  display: -webkit-box;
  -webkit-line-clamp: 2;
  -webkit-box-orient: vertical;
  overflow: hidden;
}

:global(.notif-popper) {
  max-width: calc(100vw - 24px);
}

/* ---------- 移动端适配 ---------- */
@media (max-width: 992px) {
  .sidebar-mask {
    display: block;
    position: fixed;
    inset: 0;
    z-index: 2000;
    background: rgba(15, 23, 42, 0.45);
  }

  .sidebar {
    position: fixed;
    top: 0;
    bottom: 0;
    left: 0;
    width: min(264px, 82vw) !important;
    max-width: 82vw;
    transform: translateX(-100%);
    visibility: hidden;
    transition: transform 0.24s ease, visibility 0.24s ease;
    box-shadow: 12px 0 32px rgba(15, 23, 42, 0.16);
  }

  .sidebar.is-open {
    transform: translateX(0);
    visibility: visible;
  }

  .header {
    height: 56px;
    padding: 0 12px;
    gap: 8px;
  }

  .header-title {
    font-size: 16px;
    padding-left: 10px;
  }

  .header-title::before {
    height: 14px;
  }

  .header-right {
    gap: 10px;
  }

  .user-text {
    display: none;
  }

  .main-content {
    padding: 12px !important;
    padding-bottom: calc(94px + env(safe-area-inset-bottom, 0px)) !important;
  }

  /* 软键盘弹起时内容区不再为底部导航预留空白，让输入框有更大可视空间 */
  .app-shell.keyboard-open .main-content {
    padding-bottom: 12px !important;
  }
}

/* ---------- 移动端悬浮胶囊底部导航栏（替代左侧菜单，溢出入口收入「更多」抽屉） ---------- */
.bottom-nav {
  position: fixed;
  left: 50%;
  bottom: calc(10px + env(safe-area-inset-bottom, 0px));
  transform: translateX(-50%);
  z-index: 1500;
  display: flex;
  align-items: stretch;
  gap: 2px;
  width: min(calc(100vw - 24px), 480px);
  height: 68px;
  padding: 6px;
  border-radius: 999px;
  border: 1px solid rgba(226, 232, 240, 0.9);
  background: rgba(255, 255, 255, 0.96);
  -webkit-backdrop-filter: blur(14px);
  backdrop-filter: blur(14px);
  box-shadow:
    0 12px 32px rgba(15, 23, 42, 0.16),
    0 2px 8px rgba(15, 23, 42, 0.06);
  transition: transform 0.2s ease, opacity 0.2s ease, visibility 0.2s ease;
}

/* 软键盘弹起时底部导航下滑隐藏，避免随可视视口缩小上浮遮挡输入区域 */
.app-shell.keyboard-open .bottom-nav {
  transform: translateX(-50%) translateY(calc(100% + 28px + env(safe-area-inset-bottom, 0px)));
  opacity: 0;
  visibility: hidden;
  pointer-events: none;
}

.bottom-nav-item {
  flex: 1 1 0;
  min-width: 0;
  display: flex;
  flex-direction: column;
  align-items: center;
  justify-content: center;
  gap: 2px;
  padding: 4px 2px;
  border: none;
  border-radius: 999px;
  background: transparent;
  color: #0f172a;
  font-family: inherit;
  font-size: 12px;
  font-weight: 600;
  line-height: 1.15;
  text-decoration: none;
  cursor: pointer;
  -webkit-tap-highlight-color: transparent;
  transition: color 0.18s ease, background-color 0.18s ease;
}

.bottom-nav-item span {
  max-width: 100%;
  overflow: hidden;
  text-overflow: ellipsis;
  white-space: nowrap;
}

.bottom-nav-item .el-icon {
  flex-shrink: 0;
}

.bottom-nav-item.active {
  color: #2563eb;
  background: #eef1f6;
}

.bottom-nav-item:active {
  background: #f1f5f9;
}

.bottom-nav-item.active:active {
  background: #e4e9f2;
}

.bottom-nav-item:focus-visible {
  outline: 2px solid #93c5fd;
  outline-offset: -2px;
}

@media (max-width: 520px) {
  .role-tag {
    display: none;
  }

  .header-title {
    font-size: 15px;
  }

  .header-right {
    gap: 8px;
  }

  .logout-btn {
    padding: 0 2px;
  }
}

@media (prefers-reduced-motion: reduce) {
  .sidebar,
  .side-menu :deep(.el-menu-item),
  .sidebar-close,
  .bottom-nav-item,
  .bottom-nav {
    transition: none;
  }
}
</style>
