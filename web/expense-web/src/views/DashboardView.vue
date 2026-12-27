<script setup lang="ts">
import { computed, onBeforeUnmount, onMounted, ref } from 'vue'
import { useRouter } from 'vue-router'
import request from '../utils/request'
import { formatDateTime, formatRelativeTime } from '../utils/format'
import { subscribeRealtime } from '../utils/realtime'
import type {
  DashboardClaimProgress,
  DashboardNotice,
  DashboardOverview,
  DashboardPrompt
} from '../types/api'

interface StatCard {
  key: string
  label: string
  value: number
  unit: string
  hint: string
  tone: string
}

interface VisualStep {
  label: string
  state: 'done' | 'active' | 'pending' | 'error' | 'muted'
}

const router = useRouter()
const overview = ref<DashboardOverview | null>(null)
const loading = ref(true)
const connected = ref(false)
const lastLoadedAt = ref<Date | null>(null)
const archiveOpen = ref(false)

// 已办结单据统一收入“收纳空间”，不占用主看板位置
const ARCHIVED_STATUSES = ['Completed', 'AuditRejected', 'Cancelled']
const activeClaims = computed(() =>
  (overview.value?.claims ?? []).filter((claim) => !ARCHIVED_STATUSES.includes(claim.status))
)
const archivedClaims = computed(() =>
  (overview.value?.claims ?? []).filter((claim) => ARCHIVED_STATUSES.includes(claim.status))
)

let unsubscribeRealtime: (() => void) | null = null
let pollTimer: ReturnType<typeof setInterval> | null = null
let refreshDebounce: ReturnType<typeof setTimeout> | null = null

async function loadData(showLoading = false) {
  if (showLoading) loading.value = true
  try {
    const res = await request.get('/dashboard/overview')
    overview.value = (res.data as { data: DashboardOverview }).data
    lastLoadedAt.value = new Date()
  } catch {
    // 错误已由拦截器提示；保留上次数据
  } finally {
    if (showLoading) loading.value = false
  }
}

function scheduleRealtimeRefresh() {
  if (refreshDebounce) return
  refreshDebounce = setTimeout(() => {
    refreshDebounce = null
    void loadData(false)
  }, 180)
}

function handleFocus() {
  void loadData(false)
}

onMounted(async () => {
  await loadData(true)
  unsubscribeRealtime = subscribeRealtime(
    () => scheduleRealtimeRefresh(),
    (status) => {
      connected.value = status
    }
  )
  // 30 秒兜底轮询：即使 SSE 断线也能在看板上看到最新进度
  pollTimer = window.setInterval(() => loadData(false), 30000)
  window.addEventListener('focus', handleFocus)
})

onBeforeUnmount(() => {
  unsubscribeRealtime?.()
  if (pollTimer) clearInterval(pollTimer)
  if (refreshDebounce) clearTimeout(refreshDebounce)
  window.removeEventListener('focus', handleFocus)
})

function formatMoney(value: number | string | null | undefined): string {
  return Number(value || 0).toLocaleString('zh-CN', { minimumFractionDigits: 2, maximumFractionDigits: 2 })
}

const roleDescription = computed(() => {
  switch (overview.value?.role) {
    case 'Employee':
      return '这里汇总你的全部报销单：先看「下一步提示」了解现在该做什么，再看每张单据走到了哪一步，审批、打款、退回都会实时同步。'
    case 'DeptManager':
      return '关注本部门待你审批的单据与整体报销进度；审批、打款、退回都会实时刷新看板，当前待审单据会排在最前面。'
    case 'Finance':
      return '关注财务审批节点与待打款队列；确认打款或填写原因拒绝退回后，申请人与领导的看板会实时更新。'
    case 'Leader':
      return '关注大额报销终审待办与全公司报销进度；待你终审的单据优先展示，处理结果会实时同步给申请人与财务。'
    default:
      return '查看全公司报销运行状态与在途单据；用户、费用科目、审批规则与部门预算维护请使用左侧管理菜单。'
  }
})

const statCards = computed<StatCard[]>(() => {
  const o = overview.value
  if (!o) return []
  const c = o.counts
  switch (o.role) {
    case 'Employee':
      return [
        { key: 'todo', label: o.todoLabel, value: o.todoCount, unit: '项', hint: o.todoHint, tone: 'orange' },
        { key: 'approving', label: '审批中', value: c.pendingApproval, unit: '笔', hint: `在途金额 ¥${formatMoney(o.pendingAmount)}`, tone: 'blue' },
        { key: 'paying', label: '待打款', value: c.pendingPayment, unit: '笔', hint: '审批已通过，等待财务打款', tone: 'purple' },
        { key: 'done', label: '已完成', value: c.completed, unit: '笔', hint: `归档金额 ¥${formatMoney(o.completedAmount)}`, tone: 'green' }
      ]
    case 'DeptManager':
      return [
        { key: 'todo', label: o.todoLabel, value: o.todoCount, unit: '笔', hint: o.todoHint, tone: 'orange' },
        { key: 'approving', label: '本部门审批中', value: c.pendingApproval, unit: '笔', hint: `在途金额 ¥${formatMoney(o.pendingAmount)}`, tone: 'blue' },
        { key: 'paying', label: '本部门待打款', value: c.pendingPayment, unit: '笔', hint: '等待财务复核与打款', tone: 'purple' },
        { key: 'done', label: '本部门已完成', value: c.completed, unit: '笔', hint: `归档金额 ¥${formatMoney(o.completedAmount)}`, tone: 'green' }
      ]
    case 'Finance':
      return [
        { key: 'todo', label: '待财务复核', value: c.myPendingApproval, unit: '笔', hint: '当前审批节点角色为财务', tone: 'orange' },
        { key: 'paying', label: '待打款复核', value: c.myPendingPayment, unit: '笔', hint: '可确认打款或填写原因拒绝退回', tone: 'blue' },
        { key: 'done', label: '已完成归档', value: c.completed, unit: '笔', hint: `归档金额 ¥${formatMoney(o.completedAmount)}`, tone: 'green' },
        { key: 'returned', label: '已退回/撤回', value: c.rejected + c.withdrawn, unit: '笔', hint: `涉及金额 ¥${formatMoney(o.returnedAmount)}`, tone: 'red' }
      ]
    case 'Leader':
      return [
        { key: 'todo', label: o.todoLabel, value: o.todoCount, unit: '笔', hint: o.todoHint, tone: 'orange' },
        { key: 'approving', label: '全公司审批中', value: c.pendingApproval, unit: '笔', hint: `在途金额 ¥${formatMoney(o.pendingAmount)}`, tone: 'blue' },
        { key: 'paying', label: '待打款', value: c.pendingPayment, unit: '笔', hint: '等待财务复核与打款', tone: 'purple' },
        { key: 'done', label: '已完成', value: c.completed, unit: '笔', hint: `归档金额 ¥${formatMoney(o.completedAmount)}`, tone: 'green' }
      ]
    default:
      return [
        { key: 'total', label: '全公司单据', value: c.total, unit: '张', hint: '不含草稿的已提交单据', tone: 'blue' },
        { key: 'approving', label: '审批中', value: c.pendingApproval, unit: '笔', hint: `在途金额 ¥${formatMoney(o.pendingAmount)}`, tone: 'orange' },
        { key: 'paying', label: '待打款', value: c.pendingPayment, unit: '笔', hint: '等待财务复核与打款', tone: 'purple' },
        { key: 'done', label: '已完成', value: c.completed, unit: '笔', hint: `归档金额 ¥${formatMoney(o.completedAmount)}`, tone: 'green' }
      ]
  }
})

const listLinkText = computed(() => {
  switch (overview.value?.role) {
    case 'Employee': return '查看全部我的报销'
    case 'Finance': return (overview.value?.counts.myPendingPayment || 0) > 0 ? '进入财务打款列表' : '进入审批待办'
    case 'Admin': return '查看统计报表'
    default: return '进入审批待办'
  }
})

const listLinkPath = computed(() => {
  const o = overview.value
  if (!o) return '/dashboard'
  if (o.role === 'Employee') return '/claims/my'
  if (o.role === 'Finance') return o.counts.myPendingPayment > 0 ? '/finance/payment' : '/approval/todo'
  if (o.role === 'Admin') return '/stats'
  return '/approval/todo'
})

const emptyClaimsText = computed(() => {
  if ((overview.value?.claims.length ?? 0) > 0) return '当前没有进行中的单据，已办结单据已收纳在下方'
  return overview.value?.role === 'Employee'
    ? '你还没有报销记录，点击下方按钮新建第一张报销单'
    : '当前数据范围内没有可展示的报销单据'
})

function promptButtonType(prompt: DashboardPrompt, index: number): 'primary' | 'danger' | 'warning' | 'default' {
  if (index !== 0) return 'default'
  if (prompt.tone === 'danger') return 'danger'
  if (prompt.tone === 'warning') return 'warning'
  return 'primary'
}

function openPrompt(prompt: DashboardPrompt) {
  if (prompt.targetPath) router.push(prompt.targetPath)
}

function statusTagType(status: string): 'primary' | 'success' | 'info' | 'warning' | 'danger' {
  switch (status) {
    case 'PendingApproval': return 'warning'
    case 'PendingPayment': return 'primary'
    case 'Completed': return 'success'
    case 'Rejected':
    case 'AuditRejected': return 'danger'
    default: return 'info'
  }
}

function isFinanceRejected(claim: DashboardClaimProgress): boolean {
  return claim.status === 'Rejected'
    && claim.approvalSteps.length > 0
    && claim.approvalSteps.every((s) => s.nodeStatus === 'Approved')
}

function visualSteps(claim: DashboardClaimProgress): VisualStep[] {
  const submit: VisualStep = { label: '提交申请', state: 'done' }
  const approval: VisualStep = { label: '多级审批', state: 'pending' }
  const payment: VisualStep = { label: '财务打款', state: 'pending' }
  const audit: VisualStep = { label: '事后稽核', state: 'pending' }

  if (claim.status === 'Draft') {
    return [
      { ...submit, state: 'active' },
      approval,
      payment,
      audit
    ]
  }
  if (claim.status === 'PendingApproval') {
    return [submit, { ...approval, state: 'active' }, payment, audit]
  }
  if (claim.status === 'PendingPayment') {
    return [submit, { ...approval, state: 'done' }, { ...payment, state: 'active' }, audit]
  }
  if (claim.status === 'Completed') {
    return [
      submit,
      { ...approval, state: 'done' },
      { ...payment, state: 'done' },
      { label: '完成归档', state: 'done' }
    ]
  }
  if (claim.status === 'Rejected') {
    if (isFinanceRejected(claim)) {
      return [submit, { ...approval, state: 'done' }, { ...payment, state: 'error' }, audit]
    }
    return [submit, { ...approval, state: 'error' }, payment, audit]
  }
  if (claim.status === 'Withdrawn') {
    return [submit, { ...approval, state: 'muted' }, payment, audit]
  }
  if (claim.status === 'AuditRejected') {
    return [
      submit,
      { ...approval, state: 'done' },
      { ...payment, state: 'done' },
      { label: '稽核驳回', state: 'error' }
    ]
  }
  return [
    { ...submit, state: claim.submittedAt ? 'muted' : 'done' },
    { ...approval, state: 'muted' },
    { ...payment, state: 'muted' },
    { ...audit, state: 'muted' }
  ]
}

function statusHint(claim: DashboardClaimProgress): string {
  switch (claim.status) {
    case 'Draft':
      return '提交后才会占用部门预算并进入审批'
    case 'PendingApproval':
      return claim.actionable ? '当前节点等待您处理' : '审批中，请耐心等待当前节点处理'
    case 'PendingPayment':
      return claim.actionable ? '请核对票据后确认打款或拒绝退回' : '审批已通过，等待财务复核打款'
    case 'Completed':
      return '财务已确认打款，流程已归档'
    case 'Rejected':
      return isFinanceRejected(claim) ? '财务已拒绝打款，可修改后重新提交' : '审批未通过，可修改后重新提交'
    case 'Withdrawn':
      return '已撤回，可修改后重新提交或作废'
    case 'AuditRejected':
      return '事后稽核认定造假驳回，终态不可重提，配合追回款项'
    default:
      return '单据已作废，流程终止'
  }
}

function openClaim(claim: DashboardClaimProgress) {
  router.push(`/claims/detail/${claim.id}`)
}

async function handleNotice(notice: DashboardNotice) {
  if (!notice.isRead) {
    try {
      await request.post(`/notifications/${notice.id}/read`)
      notice.isRead = true
      if (overview.value && overview.value.unreadCount > 0) overview.value.unreadCount--
    } catch {
      return
    }
  }
  if (notice.relatedClaimId) router.push(`/claims/detail/${notice.relatedClaimId}`)
}
</script>

<template>
  <div v-loading="loading" class="dashboard-page">
    <template v-if="overview">
      <el-card shadow="never" class="hero-card">
        <div class="hero-row">
          <div class="hero-main">
            <div class="greeting">{{ overview.greeting }}</div>
            <div class="hero-title">
              <el-tag :type="overview.role === 'Admin' ? 'danger' : overview.role === 'Finance' ? 'warning' : overview.role === 'Leader' ? 'success' : 'primary'" effect="plain">
                {{ overview.roleLabel }}
              </el-tag>
              <span>{{ overview.scopeLabel }}</span>
            </div>
            <div class="hero-desc">{{ roleDescription }}</div>
          </div>
          <div class="live-box">
            <div class="live-row">
              <span class="live-dot" :class="{ online: connected }"></span>
              <span class="live-text">{{ connected ? '实时同步中' : '实时连接重连中，30 秒兜底刷新' }}</span>
            </div>
            <div class="live-sub" :title="formatDateTime(overview.serverTime)">
              最近更新：{{ lastLoadedAt ? formatRelativeTime(lastLoadedAt.toISOString()) : '刚刚' }} · {{ formatDateTime(overview.serverTime) }}
            </div>
            <el-button size="small" :loading="loading" @click="loadData(true)">立即刷新</el-button>
          </div>
        </div>
      </el-card>

      <div class="summary-grid">
        <div v-for="card in statCards" :key="card.key" class="summary-card" :class="`tone-${card.tone}`">
          <div class="summary-label">{{ card.label }}</div>
          <div class="summary-value">{{ card.value }}<span class="summary-unit">{{ card.unit }}</span></div>
          <div class="summary-hint">{{ card.hint }}</div>
        </div>
      </div>

      <div class="main-grid">
        <div class="main-left">
          <el-card shadow="never" class="section-card prompt-card">
            <template #header>
              <div class="section-head">
                <div>
                  <span class="section-title">下一步提示</span>
                  <span class="section-sub">按你的角色与单据最新状态自动生成 · 首条为当前最优先事项</span>
                </div>
              </div>
            </template>
            <div v-if="overview.prompts.length" class="prompt-list">
              <div
                v-for="(prompt, index) in overview.prompts"
                :key="prompt.key"
                class="prompt-item"
                :class="[`prompt-${prompt.tone}`, { primary: index === 0 }]"
              >
                <div class="prompt-body">
                  <div class="prompt-title">
                    <span class="prompt-mark">{{ index === 0 ? '优先' : '提示' }}</span>
                    <span>{{ prompt.title }}</span>
                    <el-tag v-if="prompt.count > 0" size="small" effect="plain">{{ prompt.count }}</el-tag>
                  </div>
                  <div class="prompt-desc">{{ prompt.description }}</div>
                </div>
                <el-button
                  size="default"
                  :type="promptButtonType(prompt, index)"
                  :plain="index !== 0"
                  @click="openPrompt(prompt)"
                >
                  {{ prompt.actionText }} →
                </el-button>
              </div>
            </div>
            <el-empty v-else :image-size="60" description="当前没有待办提示" />
          </el-card>

          <el-card shadow="never" class="section-card">
            <template #header>
              <div class="section-head">
                <div>
                  <span class="section-title">单据进度看板</span>
                  <span class="section-sub">
                    当前展示进行中单据 {{ activeClaims.length }} 张<template v-if="archivedClaims.length"> · {{ archivedClaims.length }} 张已办结收入收纳</template> · 进度随审批/打款/退回实时更新
                  </span>
                </div>
                <el-button link type="primary" @click="router.push(listLinkPath)">{{ listLinkText }} →</el-button>
              </div>
            </template>

            <div v-if="activeClaims.length" class="claim-grid">
              <div
                v-for="claim in activeClaims"
                :key="claim.id"
                class="claim-card"
                :class="{ actionable: claim.actionable }"
              >
                <div class="claim-head">
                  <div class="claim-title-wrap">
                    <el-tag v-if="claim.actionable" type="danger" effect="dark" size="small">待你处理</el-tag>
                    <span class="claim-title" :title="claim.title">{{ claim.title }}</span>
                  </div>
                  <el-tag :type="statusTagType(claim.status)" size="small" effect="plain">{{ claim.statusLabel }}</el-tag>
                </div>

                <div class="claim-meta">
                  <span class="claim-no">{{ claim.claimNo }}</span>
                  <span v-if="overview.role !== 'Employee'" class="claim-applicant">{{ claim.applicantName }} · {{ claim.departmentName }}</span>
                  <b class="claim-amount">¥ {{ formatMoney(claim.totalAmount) }}</b>
                </div>

                <div class="progress-hint" :class="{ active: claim.actionable }">
                  {{ claim.progressHint }}
                  <span class="updated">· 更新于 {{ formatRelativeTime(claim.updatedAt) }}</span>
                </div>

                <div class="progress-track">
                  <div v-for="(step, idx) in visualSteps(claim)" :key="idx" class="progress-seg" :class="`step-${step.state}`">
                    <div class="seg-bar"></div>
                    <div class="seg-label">{{ step.label }}</div>
                  </div>
                </div>

                <div class="claim-foot">
                  <span class="claim-status-hint">{{ statusHint(claim) }}</span>
                  <div class="claim-actions">
                    <el-button v-if="claim.actionable" type="primary" size="small" @click="openClaim(claim)">
                      {{ claim.actionText || '去处理' }}
                    </el-button>
                    <el-button size="small" @click="openClaim(claim)">查看详情</el-button>
                  </div>
                </div>
              </div>
            </div>

            <el-empty v-else :image-size="70" :description="emptyClaimsText">
              <el-button v-if="overview.role === 'Employee'" type="primary" @click="router.push('/claims/create')">新建报销单</el-button>
            </el-empty>

            <!-- 已办结单据收纳空间：默认折叠，不占用主看板 -->
            <div v-if="archivedClaims.length" class="archive-box" :class="{ open: archiveOpen }">
              <button
                type="button"
                class="archive-toggle"
                :aria-expanded="archiveOpen"
                aria-controls="archived-claims"
                @click="archiveOpen = !archiveOpen"
              >
                <span class="archive-toggle-left">
                  <span class="archive-icon" aria-hidden="true">
                    <el-icon :size="15"><Folder /></el-icon>
                  </span>
                  <span class="archive-title">已办结单据收纳</span>
                  <span class="archive-count">{{ archivedClaims.length }} 张</span>
                  <span class="archive-hint">已完成归档 / 稽核驳回 / 已作废，点击{{ archiveOpen ? '收起' : '展开' }}查看</span>
                </span>
                <el-icon class="archive-arrow" :class="{ open: archiveOpen }"><ArrowDown /></el-icon>
              </button>

              <div v-show="archiveOpen" id="archived-claims" class="archive-list">
                <div v-for="claim in archivedClaims" :key="claim.id" class="archive-item">
                  <div class="archive-item-main">
                    <div class="archive-item-top">
                      <span class="archive-item-title" :title="claim.title">{{ claim.title }}</span>
                      <el-tag :type="statusTagType(claim.status)" size="small" effect="plain">{{ claim.statusLabel }}</el-tag>
                    </div>
                    <div class="archive-item-meta">
                      <span class="claim-no">{{ claim.claimNo }}</span>
                      <span v-if="overview.role !== 'Employee'">{{ claim.applicantName }} · {{ claim.departmentName }}</span>
                      <span>更新于 {{ formatRelativeTime(claim.updatedAt) }}</span>
                    </div>
                  </div>
                  <div class="archive-item-right">
                    <b class="archive-item-amount">¥ {{ formatMoney(claim.totalAmount) }}</b>
                    <el-button size="small" @click="openClaim(claim)">查看详情</el-button>
                  </div>
                </div>
              </div>
            </div>
          </el-card>
        </div>

        <div class="main-right">
          <el-card shadow="never" class="section-card">
            <template #header>
              <div class="section-head">
                <span class="section-title">最近通知</span>
                <el-tag v-if="overview.unreadCount > 0" type="danger" size="small" effect="dark">{{ overview.unreadCount }} 条未读</el-tag>
                <el-tag v-else type="success" size="small" effect="plain">全部已读</el-tag>
              </div>
            </template>
            <div v-if="overview.notices.length" class="notice-list">
              <div
                v-for="notice in overview.notices"
                :key="notice.id"
                class="notice-item"
                :class="{ unread: !notice.isRead, clickable: !!notice.relatedClaimId }"
                @click="handleNotice(notice)"
              >
                <div class="notice-head">
                  <span class="notice-title">
                    <span v-if="!notice.isRead" class="unread-dot"></span>{{ notice.title }}
                  </span>
                  <span class="notice-time">{{ formatRelativeTime(notice.createdAt) }}</span>
                </div>
                <div class="notice-content">{{ notice.content }}</div>
              </div>
            </div>
            <el-empty v-else :image-size="60" description="暂时没有通知消息" />
            <div class="notice-tip">审批、打款、退回与消息已读都会实时同步到看板和右上角消息铃铛。</div>
          </el-card>

          <el-card shadow="never" class="section-card">
            <template #header>
              <div class="section-head">
                <span class="section-title">报销流程速览</span>
              </div>
            </template>
            <div class="flow-list">
              <div class="flow-item">
                <span class="flow-no">1</span>
                <div><b>填报提交</b><small>完善明细与附件；提交时校验重复发票和部门预算</small></div>
              </div>
              <div class="flow-item">
                <span class="flow-no">2</span>
                <div><b>多级审批</b><small>按金额匹配规则：主管 / 财务 / 分管领导；驳回需填写意见</small></div>
              </div>
              <div class="flow-item">
                <span class="flow-no">3</span>
                <div><b>财务复核打款</b><small>核对票据后确认打款；不合规可填写原因拒绝退回修改</small></div>
              </div>
              <div class="flow-item">
                <span class="flow-no">4</span>
                <div><b>完成归档</b><small>确认打款后完成，已归档单据进入统计报表</small></div>
              </div>
              <div class="flow-item">
                <span class="flow-no">5</span>
                <div><b>事后稽核</b><small>财务/管理员可抽查已归档单据；发现造假则驳回、释放预算并锁定发票</small></div>
              </div>
            </div>
          </el-card>
        </div>
      </div>
    </template>

    <el-empty v-else-if="!loading" description="看板加载失败，请检查后端服务后重试">
      <el-button type="primary" @click="loadData(true)">重新加载</el-button>
    </el-empty>
  </div>
</template>

<style scoped>
.dashboard-page {
  min-height: 300px;
}

.hero-card {
  margin-bottom: 16px;
  border-radius: 10px;
  border: 1px solid #e4ecf7;
  background: linear-gradient(135deg, #f7fbff 0%, #ffffff 65%);
}

.hero-row {
  display: flex;
  justify-content: space-between;
  align-items: flex-start;
  gap: 20px;
  flex-wrap: wrap;
}

.hero-main {
  flex: 1;
  min-width: 280px;
}

.greeting {
  font-size: 22px;
  font-weight: 700;
  color: #1f2d3d;
  margin-bottom: 8px;
}

.hero-title {
  display: flex;
  align-items: center;
  gap: 10px;
  font-size: 15px;
  font-weight: 600;
  color: #409eff;
  margin-bottom: 8px;
}

.hero-desc {
  font-size: 13px;
  color: #606266;
  line-height: 1.7;
}

.live-box {
  min-width: 240px;
  max-width: 330px;
  background: #fff;
  border: 1px solid #ebeef5;
  border-radius: 8px;
  padding: 12px 14px;
  display: flex;
  flex-direction: column;
  gap: 7px;
  align-items: flex-start;
}

.live-row {
  display: flex;
  align-items: center;
  gap: 8px;
}

.live-dot {
  width: 9px;
  height: 9px;
  border-radius: 50%;
  background: #e6a23c;
  flex-shrink: 0;
}

.live-dot.online {
  background: #67c23a;
  box-shadow: 0 0 0 3px rgba(103, 194, 58, 0.16);
}

.live-text {
  font-size: 13px;
  font-weight: 600;
  color: #303133;
}

.live-sub {
  font-size: 12px;
  color: #909399;
  line-height: 1.5;
}

.summary-grid {
  display: grid;
  grid-template-columns: repeat(4, minmax(0, 1fr));
  gap: 16px;
  margin-bottom: 16px;
}

@media (max-width: 1100px) {
  .summary-grid {
    grid-template-columns: repeat(2, minmax(0, 1fr));
  }
}

.summary-card {
  background: #fff;
  border-radius: 8px;
  padding: 16px 18px;
  border-left: 4px solid #409eff;
  box-shadow: 0 1px 4px rgba(0, 0, 0, 0.05);
}

.summary-card.tone-orange { border-left-color: #e6a23c; }
.summary-card.tone-blue { border-left-color: #409eff; }
.summary-card.tone-purple { border-left-color: #8e6ad8; }
.summary-card.tone-green { border-left-color: #67c23a; }
.summary-card.tone-red { border-left-color: #f56c6c; }

.summary-label {
  font-size: 13px;
  color: #909399;
  margin-bottom: 6px;
}

.summary-value {
  font-size: 26px;
  font-weight: 700;
  color: #303133;
  line-height: 1.3;
}

.summary-unit {
  font-size: 13px;
  font-weight: 400;
  color: #909399;
  margin-left: 5px;
}

.summary-hint {
  margin-top: 6px;
  font-size: 12px;
  color: #909399;
  line-height: 1.5;
}

.main-grid {
  display: grid;
  grid-template-columns: minmax(0, 1fr) 320px;
  gap: 16px;
  align-items: start;
}

@media (max-width: 1150px) {
  .main-grid {
    grid-template-columns: 1fr;
  }
}

.main-left,
.main-right {
  display: flex;
  flex-direction: column;
  gap: 16px;
  min-width: 0;
}

.section-card {
  border-radius: 8px;
}

:deep(.section-card .el-card__header) {
  padding: 14px 18px;
}

.section-head {
  display: flex;
  justify-content: space-between;
  align-items: center;
  gap: 12px;
  flex-wrap: wrap;
}

.section-title {
  font-size: 15px;
  font-weight: 600;
  color: #303133;
  margin-right: 10px;
}

.section-sub {
  font-size: 12px;
  color: #909399;
}

/* 下一步提示 */
.prompt-list {
  display: flex;
  flex-direction: column;
  gap: 10px;
}

.prompt-item {
  display: flex;
  justify-content: space-between;
  align-items: center;
  gap: 16px;
  padding: 13px 14px;
  border-radius: 8px;
  border: 1px solid #ebeef5;
  border-left: 4px solid #909399;
  background: #fafafa;
}

.prompt-item.primary {
  background: #f2f8ff;
  border-color: #b3d8ff;
  border-left-color: #409eff;
}

.prompt-item.prompt-danger {
  border-left-color: #f56c6c;
  background: #fff8f8;
}

.prompt-item.prompt-warning {
  border-left-color: #e6a23c;
  background: #fffdf6;
}

.prompt-item.prompt-primary {
  border-left-color: #409eff;
  background: #f4f9ff;
}

.prompt-item.prompt-info {
  border-left-color: #409eff;
}

.prompt-item.prompt-success {
  border-left-color: #67c23a;
  background: #f8fdf5;
}

.prompt-body {
  flex: 1;
  min-width: 0;
}

.prompt-title {
  display: flex;
  align-items: center;
  gap: 8px;
  font-size: 14px;
  font-weight: 600;
  color: #303133;
  flex-wrap: wrap;
}

.prompt-mark {
  display: inline-block;
  font-size: 11px;
  font-weight: 600;
  color: #fff;
  background: #909399;
  border-radius: 4px;
  padding: 1px 6px;
}

.prompt-item.primary .prompt-mark {
  background: #409eff;
}

.prompt-item.prompt-danger.primary .prompt-mark {
  background: #f56c6c;
}

.prompt-item.prompt-warning.primary .prompt-mark {
  background: #e6a23c;
}

.prompt-desc {
  margin-top: 5px;
  font-size: 12px;
  color: #606266;
  line-height: 1.65;
}

/* 单据进度卡片 */
.claim-grid {
  display: grid;
  grid-template-columns: repeat(2, minmax(0, 1fr));
  gap: 14px;
}

@media (max-width: 1320px) {
  .claim-grid {
    grid-template-columns: 1fr;
  }
}

.claim-card {
  border: 1px solid #ebeef5;
  border-radius: 8px;
  padding: 14px;
  background: #fff;
  display: flex;
  flex-direction: column;
  gap: 9px;
  transition: box-shadow 0.2s;
}

.claim-card.actionable {
  border-color: #b3d8ff;
  box-shadow: 0 2px 10px rgba(64, 158, 255, 0.12);
}

.claim-head {
  display: flex;
  justify-content: space-between;
  align-items: flex-start;
  gap: 8px;
}

.claim-title-wrap {
  display: flex;
  align-items: center;
  gap: 7px;
  min-width: 0;
  flex: 1;
}

.claim-title {
  font-size: 14px;
  font-weight: 600;
  color: #303133;
  overflow: hidden;
  text-overflow: ellipsis;
  white-space: nowrap;
}

.claim-meta {
  display: flex;
  align-items: center;
  gap: 10px;
  flex-wrap: wrap;
  font-size: 12px;
  color: #909399;
}

.claim-no {
  font-family: Consolas, 'Times New Roman', monospace;
}

.claim-amount {
  margin-left: auto;
  font-size: 14px;
  color: #f56c6c;
}

.progress-hint {
  font-size: 12px;
  color: #606266;
  line-height: 1.55;
  background: #f7f8fa;
  border-radius: 5px;
  padding: 6px 9px;
}

.progress-hint.active {
  color: #2f6dbb;
  background: #edf6ff;
  font-weight: 600;
}

.updated {
  color: #909399;
  font-weight: 400;
}

.progress-track {
  display: flex;
  gap: 5px;
  margin-top: 2px;
}

.progress-seg {
  flex: 1;
  min-width: 0;
}

.seg-bar {
  height: 7px;
  border-radius: 4px;
  background: #e4e7ed;
  margin-bottom: 5px;
}

.seg-label {
  font-size: 11px;
  color: #c0c4cc;
  white-space: nowrap;
  overflow: hidden;
  text-overflow: ellipsis;
}

.progress-seg.step-done .seg-bar { background: #67c23a; }
.progress-seg.step-done .seg-label { color: #529b2e; }

.progress-seg.step-active .seg-bar {
  background: #409eff;
  box-shadow: 0 0 0 3px rgba(64, 158, 255, 0.15);
}
.progress-seg.step-active .seg-label { color: #409eff; font-weight: 600; }

.progress-seg.step-error .seg-bar { background: #f56c6c; }
.progress-seg.step-error .seg-label { color: #f56c6c; font-weight: 600; }

.progress-seg.step-muted .seg-bar { background: #dcdfe6; }
.progress-seg.step-muted .seg-label { color: #909399; }

/* 已办结单据收纳空间 */
.archive-box {
  margin-top: 14px;
  border: 1px solid #e6edf7;
  border-radius: 8px;
  background: #f8fafc;
  overflow: hidden;
}

.archive-toggle {
  display: flex;
  align-items: center;
  justify-content: space-between;
  gap: 10px;
  width: 100%;
  padding: 10px 12px;
  border: none;
  background: transparent;
  font-family: inherit;
  text-align: left;
  cursor: pointer;
  transition: background-color 0.16s ease;
}

.archive-toggle:hover {
  background: #f1f6fd;
}

.archive-toggle:focus-visible {
  outline: 2px solid #93c5fd;
  outline-offset: -2px;
}

.archive-toggle-left {
  display: flex;
  align-items: center;
  flex-wrap: wrap;
  gap: 6px 8px;
  min-width: 0;
}

.archive-icon {
  display: inline-flex;
  align-items: center;
  justify-content: center;
  width: 26px;
  height: 26px;
  border-radius: 6px;
  background: #e8f1fd;
  color: #2563eb;
  flex-shrink: 0;
}

.archive-title {
  color: #334155;
  font-size: 13px;
  font-weight: 600;
  line-height: 1.5;
}

.archive-count {
  padding: 1px 7px;
  border-radius: 999px;
  background: #e2e8f0;
  color: #475569;
  font-size: 11.5px;
  font-weight: 600;
  line-height: 1.5;
}

.archive-hint {
  color: #8a94a6;
  font-size: 11.5px;
  line-height: 1.5;
}

.archive-arrow {
  flex-shrink: 0;
  color: #64748b;
  transition: transform 0.2s ease;
}

.archive-arrow.open {
  transform: rotate(180deg);
}

.archive-list {
  display: flex;
  flex-direction: column;
  gap: 8px;
  padding: 8px;
  border-top: 1px solid #e6edf7;
  background: #ffffff;
}

.archive-item {
  display: flex;
  align-items: center;
  justify-content: space-between;
  gap: 12px;
  padding: 10px 12px;
  border: 1px solid #eef2f7;
  border-radius: 8px;
  background: #fbfcfe;
}

.archive-item-main {
  flex: 1;
  min-width: 0;
}

.archive-item-top {
  display: flex;
  align-items: center;
  gap: 8px;
  min-width: 0;
}

.archive-item-title {
  flex: 1;
  min-width: 0;
  overflow: hidden;
  text-overflow: ellipsis;
  white-space: nowrap;
  color: #303133;
  font-size: 13px;
  font-weight: 600;
  line-height: 1.5;
}

.archive-item-meta {
  display: flex;
  align-items: center;
  flex-wrap: wrap;
  gap: 4px 10px;
  margin-top: 4px;
  color: #909399;
  font-size: 11.5px;
  line-height: 1.5;
}

.archive-item-right {
  display: flex;
  flex-direction: column;
  align-items: flex-end;
  gap: 5px;
  flex-shrink: 0;
}

.archive-item-amount {
  color: #f56c6c;
  font-size: 13px;
  line-height: 1.4;
}

.claim-foot {
  display: flex;
  justify-content: space-between;
  align-items: center;
  gap: 8px;
  border-top: 1px dashed #ebeef5;
  padding-top: 9px;
  margin-top: 2px;
  flex-wrap: wrap;
}

.claim-status-hint {
  font-size: 11px;
  color: #909399;
  flex: 1;
  min-width: 150px;
}

.claim-actions {
  display: flex;
  gap: 6px;
}

/* 右栏 */
.notice-list {
  display: flex;
  flex-direction: column;
  gap: 2px;
  max-height: 430px;
  overflow-y: auto;
}

.notice-item {
  padding: 10px 8px;
  border-radius: 6px;
  border-bottom: 1px solid #f2f3f5;
}

.notice-item:last-child {
  border-bottom: none;
}

.notice-item.clickable {
  cursor: pointer;
}

.notice-item.clickable:hover {
  background: #f5f7fa;
}

.notice-item.unread {
  background: #f0f7ff;
}

.notice-head {
  display: flex;
  justify-content: space-between;
  align-items: flex-start;
  gap: 8px;
  margin-bottom: 4px;
}

.notice-title {
  font-size: 13px;
  font-weight: 600;
  color: #303133;
  line-height: 1.45;
}

.unread-dot {
  display: inline-block;
  width: 6px;
  height: 6px;
  border-radius: 50%;
  background: #f56c6c;
  margin-right: 5px;
  vertical-align: middle;
}

.notice-time {
  font-size: 11px;
  color: #909399;
  white-space: nowrap;
  flex-shrink: 0;
}

.notice-content {
  font-size: 12px;
  color: #606266;
  line-height: 1.6;
  display: -webkit-box;
  -webkit-line-clamp: 3;
  -webkit-box-orient: vertical;
  overflow: hidden;
}

.notice-tip {
  margin-top: 10px;
  font-size: 11px;
  color: #a8abb2;
  line-height: 1.5;
}

.flow-list {
  display: flex;
  flex-direction: column;
  gap: 14px;
}

.flow-item {
  display: flex;
  gap: 10px;
  align-items: flex-start;
}

.flow-no {
  width: 24px;
  height: 24px;
  border-radius: 50%;
  background: #ecf5ff;
  color: #409eff;
  font-size: 13px;
  font-weight: 700;
  display: inline-flex;
  align-items: center;
  justify-content: center;
  flex-shrink: 0;
}

.flow-item b {
  display: block;
  font-size: 13px;
  color: #303133;
  margin-bottom: 3px;
}

.flow-item small {
  font-size: 12px;
  color: #909399;
  line-height: 1.55;
}

@media (max-width: 640px) {
  .archive-toggle {
    align-items: flex-start;
  }

  .archive-hint {
    flex-basis: 100%;
    padding-left: 34px;
  }

  .archive-item {
    align-items: flex-start;
    gap: 8px;
    padding: 10px;
  }

  .archive-item-amount {
    font-size: 12.5px;
  }
}

@media (max-width: 520px) {
  .summary-grid {
    grid-template-columns: 1fr;
  }

  .summary-value {
    font-size: 22px;
  }

  .live-box {
    min-width: 0;
    width: 100%;
    max-width: none;
  }

  .prompt-item {
    flex-direction: column;
    align-items: stretch;
  }

  .prompt-item .el-button {
    width: 100%;
  }

  .claim-meta {
    flex-wrap: wrap;
    row-gap: 6px;
  }

  .claim-foot {
    align-items: stretch;
  }

  .claim-actions {
    width: 100%;
  }

  .claim-actions .el-button {
    flex: 1;
  }
}

@media (prefers-reduced-motion: reduce) {
  .archive-toggle,
  .archive-arrow {
    transition: none;
  }
}
</style>
