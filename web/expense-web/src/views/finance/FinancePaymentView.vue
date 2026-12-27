<script setup lang="ts">
import { computed, onMounted, ref } from 'vue'
import { useRouter } from 'vue-router'
import { ElMessage } from 'element-plus'
import request from '../../utils/request'
import { formatDateTime } from '../../utils/format'
import { useIsMobile } from '../../utils/useIsMobile'
import ActionConfirmDialog from '../../components/ActionConfirmDialog.vue'
import ClaimSummaryCard from '../../components/ClaimSummaryCard.vue'
import type { ClaimDetail, ClaimSummary } from '../../types/api'

interface SummaryItem {
  label: string
  value: string
  highlight?: boolean
}

interface PendingAction {
  kind: 'pay' | 'reject'
  row: ClaimSummary
}

interface FinanceConfirmConfig {
  variant: 'pay' | 'reject'
  title: string
  description: string
  confirmText: string
  keyword?: string
  keywordLabel?: string
  reasonRequired?: boolean
  reasonLabel?: string
  reasonPlaceholder?: string
  summary: SummaryItem[]
  hint: string
}

const router = useRouter()
const isMobile = useIsMobile()
const list = ref<ClaimSummary[]>([])
const loading = ref(false)
const payingId = ref<number | null>(null)
const rejectingId = ref<number | null>(null)

const confirmVisible = ref(false)
const pendingAction = ref<PendingAction | null>(null)
const rejectReason = ref('')

const confirmLoading = computed(() =>
  pendingAction.value?.kind === 'pay' ? payingId.value !== null : rejectingId.value !== null
)

const confirmDialog = computed<FinanceConfirmConfig>(() => {
  const action = pendingAction.value
  const row = action?.row
  const summary: SummaryItem[] = row
    ? [
        { label: '报销单号', value: row.claimNo },
        { label: '报销事由', value: row.title },
        { label: '申请人', value: `${row.applicantName} · ${row.departmentName}` },
        { label: '打款金额', value: `¥ ${Number(row.totalAmount).toFixed(2)}`, highlight: true }
      ]
    : []

  if (action?.kind === 'reject') {
    return {
      variant: 'reject',
      title: '拒绝打款 / 退回修改',
      description: '拒绝后单据退回申请人「已驳回」，预算与发票占用立即释放，申请人可修改后重新提交。',
      confirmText: '确认拒绝打款',
      reasonRequired: true,
      reasonLabel: '拒绝打款原因',
      reasonPlaceholder: '请填写具体退回原因（必填，1~500 字）',
      summary,
      hint: '退回原因将同步通知申请人'
    }
  }
  return {
    variant: 'pay',
    title: '确认打款',
    description: '请确认已核对发票明细与附件无误。打款后单据转为「已完成」并归档，不可撤回。',
    confirmText: '确认打款',
    keyword: '打款',
    keywordLabel: '请输入「打款」以确认打款',
    summary,
    hint: '确认后将写入财务打款记录并通知申请人'
  }
})

async function loadData() {
  loading.value = true
  try {
    const res = await request.get('/finance/payments')
    list.value = (res.data as { data: ClaimSummary[] }).data
  } catch {
    // 错误已由拦截器提示
  } finally {
    loading.value = false
  }
}

function openPayConfirm(row: ClaimSummary) {
  rejectReason.value = ''
  pendingAction.value = { kind: 'pay', row }
  confirmVisible.value = true
}

function openRejectConfirm(row: ClaimSummary) {
  rejectReason.value = ''
  pendingAction.value = { kind: 'reject', row }
  confirmVisible.value = true
}

function closeConfirm() {
  confirmVisible.value = false
  pendingAction.value = null
  rejectReason.value = ''
}

async function handleConfirmAction() {
  const action = pendingAction.value
  if (!action) return
  const row = action.row
  const reason = rejectReason.value.trim()

  if (action.kind === 'pay') {
    payingId.value = row.id
  } else {
    rejectingId.value = row.id
  }

  try {
    // 先拉取最新详情拿到最新 Version，避免列表打开较久导致版本过期
    const detailRes = await request.get(`/claims/${row.id}`)
    const latest = (detailRes.data as { data: ClaimDetail }).data

    if (action.kind === 'pay') {
      await request.post(`/finance/payments/${row.id}/confirm`, { version: latest.version })
      ElMessage.success(`单号 ${row.claimNo} 打款成功，已归档`)
    } else {
      await request.post(`/finance/payments/${row.id}/reject`, {
        version: latest.version,
        comment: reason
      })
      ElMessage.success(`单号 ${row.claimNo} 已拒绝打款，单据退回申请人修改`)
    }
    closeConfirm()
    await loadData()
  } catch {
    // 错误已由拦截器提示；失败后关闭弹窗并刷新列表保持最新状态
    closeConfirm()
    await loadData()
  } finally {
    payingId.value = null
    rejectingId.value = null
  }
}

onMounted(loadData)
</script>

<template>
  <div>
    <el-alert
      title="财务复核与打款说明"
      description="所有审批节点通过的单据会进入本列表。请先点击「核对详情」检查发票明细与附件（小额单虽然只经主管审批，但打款前仍需财务在此复核票据合规性）：确认无误后执行「确认打款」；票据不合规可点击「拒绝打款」退回申请人修改，退回后预算与发票占用立即释放。"
      type="info"
      :closable="false"
      show-icon
      style="margin-bottom: 16px"
    />

    <el-card>
      <div class="list-head">
        <span class="list-title">待打款单据（共 {{ list.length }} 条）</span>
        <el-button @click="loadData">刷新</el-button>
      </div>

      <!-- 手机/窄屏：卡片列表，打款/退回操作纵向铺开便于点击 -->
      <div v-if="isMobile" v-loading="loading" class="mobile-card-list finance-mobile">
        <el-empty v-if="!loading && list.length === 0" :image-size="70" description="当前没有待打款的单据" />
        <ClaimSummaryCard
          v-for="row in list"
          :key="row.id"
          :claim="row"
          :show-status="false"
          progress-text="审批已全部通过，待财务复核打款"
        >
          <template #actions>
            <el-button
              size="small"
              :disabled="payingId !== null || rejectingId !== null"
              @click="router.push(`/claims/detail/${row.id}`)"
            >
              核对详情
            </el-button>
            <el-button
              type="danger"
              plain
              size="small"
              :loading="rejectingId === row.id"
              :disabled="payingId !== null || (rejectingId !== null && rejectingId !== row.id)"
              @click="openRejectConfirm(row)"
            >
              拒绝打款
            </el-button>
            <el-button
              type="success"
              size="small"
              :loading="payingId === row.id"
              :disabled="rejectingId !== null || (payingId !== null && payingId !== row.id)"
              @click="openPayConfirm(row)"
            >
              确认打款
            </el-button>
          </template>
        </ClaimSummaryCard>
      </div>

      <!-- 桌面端：表格视图 -->
      <el-table v-else :data="list" v-loading="loading" border stripe>
        <el-table-column prop="claimNo" label="报销单号" width="160" />
        <el-table-column prop="title" label="报销事由" min-width="170" show-overflow-tooltip />
        <el-table-column prop="applicantName" label="申请人" width="110" />
        <el-table-column prop="departmentName" label="所属部门" width="110" />
        <el-table-column label="报销总额（元）" width="130" align="right">
          <template #default="{ row }">
            <b style="color: #f56c6c">¥ {{ Number(row.totalAmount).toFixed(2) }}</b>
          </template>
        </el-table-column>
        <el-table-column label="税额合计（元）" width="120" align="right">
          <template #default="{ row }">{{ Number(row.totalTaxAmount).toFixed(2) }}</template>
        </el-table-column>
        <el-table-column label="提交时间" width="170">
          <template #default="{ row }">{{ formatDateTime(row.submittedAt || row.createdAt) }}</template>
        </el-table-column>
        <el-table-column label="操作" width="300" fixed="right" align="center">
          <template #default="{ row }">
            <el-button size="small" :disabled="payingId !== null || rejectingId !== null" @click="router.push(`/claims/detail/${row.id}`)">核对详情</el-button>
            <el-button
              type="danger"
              plain
              size="small"
              :loading="rejectingId === row.id"
              :disabled="payingId !== null || (rejectingId !== null && rejectingId !== row.id)"
              @click="openRejectConfirm(row)"
            >
              拒绝打款
            </el-button>
            <el-button
              type="success"
              size="small"
              :loading="payingId === row.id"
              :disabled="rejectingId !== null || (payingId !== null && payingId !== row.id)"
              @click="openPayConfirm(row)"
            >
              确认打款
            </el-button>
          </template>
        </el-table-column>
        <template #empty>
          <el-empty description="当前没有待打款的单据" />
        </template>
      </el-table>
    </el-card>

    <ActionConfirmDialog
      v-model="confirmVisible"
      v-model:reason="rejectReason"
      :variant="confirmDialog.variant"
      :title="confirmDialog.title"
      :description="confirmDialog.description"
      :confirm-text="confirmDialog.confirmText"
      :loading="confirmLoading"
      :confirm-keyword="confirmDialog.keyword"
      :keyword-label="confirmDialog.keywordLabel"
      :reason-required="confirmDialog.reasonRequired"
      :reason-label="confirmDialog.reasonLabel"
      :reason-placeholder="confirmDialog.reasonPlaceholder"
      :summary="confirmDialog.summary"
      :hint="confirmDialog.hint"
      @confirm="handleConfirmAction"
      @cancel="closeConfirm"
    />
  </div>
</template>

<style scoped>
.list-head {
  display: flex;
  justify-content: space-between;
  align-items: center;
  gap: 12px;
  flex-wrap: wrap;
  margin-bottom: 16px;
}

.list-title {
  font-weight: 600;
  font-size: 15px;
}

.finance-mobile :deep(.mobile-card-actions .el-button) {
  flex-basis: 100%;
}

@media (max-width: 520px) {
  .list-head .el-button {
    width: 100%;
  }
}
</style>
