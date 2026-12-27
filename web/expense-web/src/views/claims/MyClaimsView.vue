<script setup lang="ts">
import { onMounted, ref } from 'vue'
import { useRouter } from 'vue-router'
import { ElMessage, ElMessageBox } from 'element-plus'
import request from '../../utils/request'
import { formatDateTime } from '../../utils/format'
import { useIsMobile } from '../../utils/useIsMobile'
import { usePagination } from '../../utils/usePagination'
import type { ClaimSummary } from '../../types/api'

const router = useRouter()
const isMobile = useIsMobile()
const list = ref<ClaimSummary[]>([])
const loading = ref(false)
const operatingId = ref<number | null>(null)
const { page, total, paged: pagedList, pageSize } = usePagination(list, 10)

async function loadData() {
  loading.value = true
  try {
    const res = await request.get('/claims/my')
    list.value = (res.data as { data: ClaimSummary[] }).data
  } catch {
    // 错误已由拦截器提示
  } finally {
    loading.value = false
  }
}

function statusTagType(status: string) {
  switch (status) {
    case 'Draft': return 'info'
    case 'PendingApproval': return 'warning'
    case 'PendingPayment': return 'primary'
    case 'Completed': return 'success'
    case 'Rejected':
    case 'AuditRejected': return 'danger'
    default: return 'info'
  }
}

function canEdit(status: string) {
  return ['Draft', 'Rejected', 'Withdrawn'].includes(status)
}

function canVoid(status: string) {
  return ['Rejected', 'Withdrawn'].includes(status)
}

function stepText(status: string, round: number, step: number) {
  return status === 'Draft' ? '未提交' : `第 ${round} 轮 · 节点 ${step}`
}

async function handleDelete(row: ClaimSummary) {
  try {
    await ElMessageBox.confirm(
      `确定删除草稿「${row.claimNo}」吗？删除后不可恢复。`,
      '删除草稿确认',
      { type: 'warning', confirmButtonText: '删除', cancelButtonText: '取消' }
    )
  } catch {
    return
  }
  operatingId.value = row.id
  try {
    await request.delete(`/claims/${row.id}`)
    ElMessage.success('草稿已删除')
    await loadData()
  } catch {
    // 错误已由拦截器提示
  } finally {
    operatingId.value = null
  }
}

async function handleVoid(row: ClaimSummary) {
  try {
    await ElMessageBox.confirm(
      `确定作废单据「${row.claimNo}」吗？作废后不可再修改或重提。`,
      '作废单据确认',
      { type: 'warning', confirmButtonText: '确认作废', cancelButtonText: '取消' }
    )
  } catch {
    return
  }
  operatingId.value = row.id
  try {
    await request.post(`/claims/${row.id}/cancel`)
    ElMessage.success('单据已作废')
    await loadData()
  } catch {
    // 错误已由拦截器提示
  } finally {
    operatingId.value = null
  }
}

onMounted(loadData)
</script>

<template>
  <el-card class="claims-card">
    <div class="claims-header">
      <div class="claims-heading">
        <div class="claims-title">我的报销</div>
        <div class="claims-sub">仅展示本人创建的单据</div>
      </div>
      <div class="claims-actions">
        <el-button @click="loadData">
          <el-icon class="btn-icon"><Refresh /></el-icon>
          刷新
        </el-button>
      </div>
    </div>

    <!-- 手机端：卡片列表，避免宽表格横向滚动 -->
    <div v-if="isMobile" v-loading="loading" class="claim-list">
      <el-empty
        v-if="!loading && list.length === 0"
        :image-size="80"
        description="暂无报销记录，可通过左侧菜单「新建报销」创建第一张报销单"
      />
      <article v-for="row in pagedList" :key="row.id" class="claim-card">
        <div class="claim-top">
          <div class="claim-title">{{ row.title }}</div>
          <el-tag :type="statusTagType(row.status)" size="small" class="claim-status">{{ row.statusLabel }}</el-tag>
        </div>

        <div class="claim-amount-row">
          <span class="claim-amount-label">报销总额</span>
          <span class="claim-amount">¥ {{ Number(row.totalAmount).toFixed(2) }}</span>
        </div>

        <div class="claim-meta">
          <div class="claim-meta-row">
            <span class="claim-meta-label">报销单号</span>
            <span class="claim-meta-value">{{ row.claimNo }}</span>
          </div>
          <div class="claim-meta-row">
            <span class="claim-meta-label">费用科目</span>
            <span class="claim-meta-value">{{ row.categoryName }} · {{ row.itemCount }} 张发票</span>
          </div>
          <div class="claim-meta-row">
            <span class="claim-meta-label">当前进度</span>
            <span class="claim-meta-value">{{ stepText(row.status, row.currentRound, row.currentStep) }}</span>
          </div>
          <div class="claim-meta-row">
            <span class="claim-meta-label">创建时间</span>
            <span class="claim-meta-value">{{ formatDateTime(row.createdAt) }}</span>
          </div>
        </div>

        <div class="claim-actions">
          <el-button type="primary" plain size="small" @click="router.push(`/claims/detail/${row.id}`)">查看详情</el-button>
          <el-button v-if="canEdit(row.status)" size="small" @click="router.push(`/claims/edit/${row.id}`)">修改</el-button>
          <el-button
            v-if="row.status === 'Draft'"
            type="danger"
            plain
            size="small"
            :loading="operatingId === row.id"
            @click="handleDelete(row)"
          >
            删除
          </el-button>
          <el-button
            v-if="canVoid(row.status)"
            type="warning"
            plain
            size="small"
            :loading="operatingId === row.id"
            @click="handleVoid(row)"
          >
            作废
          </el-button>
        </div>
      </article>
    </div>

    <!-- 桌面端：保留表格视图 -->
    <el-table v-else :data="pagedList" v-loading="loading" border stripe>
      <el-table-column prop="claimNo" label="报销单号" width="160" />
      <el-table-column prop="title" label="报销事由" min-width="160" show-overflow-tooltip />
      <el-table-column prop="categoryName" label="费用科目" width="100" />
      <el-table-column prop="itemCount" label="发票数" width="80" align="center" />
      <el-table-column prop="totalAmount" label="报销总额（元）" width="130" align="right">
        <template #default="{ row }">¥ {{ Number(row.totalAmount).toFixed(2) }}</template>
      </el-table-column>
      <el-table-column label="状态" width="100" align="center">
        <template #default="{ row }">
          <el-tag :type="statusTagType(row.status)" size="small">{{ row.statusLabel }}</el-tag>
        </template>
      </el-table-column>
      <el-table-column label="轮次/节点" width="130" align="center">
        <template #default="{ row }">{{ stepText(row.status, row.currentRound, row.currentStep) }}</template>
      </el-table-column>
      <el-table-column label="创建时间" width="170">
        <template #default="{ row }">{{ formatDateTime(row.createdAt) }}</template>
      </el-table-column>
      <el-table-column label="操作" width="230" fixed="right" align="center">
        <template #default="{ row }">
          <el-button link type="primary" @click="router.push(`/claims/detail/${row.id}`)">详情</el-button>
          <el-button v-if="canEdit(row.status)" link type="primary" @click="router.push(`/claims/edit/${row.id}`)">
            修改
          </el-button>
          <el-button
            v-if="row.status === 'Draft'"
            link
            type="danger"
            :loading="operatingId === row.id"
            @click="handleDelete(row)"
          >
            删除
          </el-button>
          <el-button
            v-if="canVoid(row.status)"
            link
            type="warning"
            :loading="operatingId === row.id"
            @click="handleVoid(row)"
          >
            作废
          </el-button>
        </template>
      </el-table-column>
      <template #empty>
        <el-empty description="暂无报销记录，可通过左侧菜单「新建报销」创建第一张报销单" />
      </template>
    </el-table>

    <div v-if="total > pageSize" class="pagination-bar">
      <el-pagination
        v-model:current-page="page"
        :page-size="pageSize"
        :total="total"
        :pager-count="5"
        layout="prev, pager, next"
        background
        small
      />
    </div>
  </el-card>
</template>

<style scoped>
.claims-header {
  display: flex;
  align-items: center;
  justify-content: space-between;
  gap: 12px;
  margin-bottom: 16px;
  flex-wrap: wrap;
}

.claims-heading {
  min-width: 0;
}

.claims-title {
  font-size: 16px;
  font-weight: 600;
  color: #0f172a;
  line-height: 1.4;
}

.claims-sub {
  margin-top: 2px;
  font-size: 12px;
  color: #909399;
}

.claims-actions {
  display: flex;
  align-items: center;
  gap: 8px;
  flex-shrink: 0;
}

.claims-actions :deep(.el-button + .el-button) {
  margin-left: 0;
}

.btn-icon {
  margin-right: 4px;
}

.pagination-bar {
  display: flex;
  justify-content: center;
  margin-top: 16px;
}

.claim-list {
  display: flex;
  flex-direction: column;
  gap: 12px;
  min-height: 160px;
}

.claim-card {
  display: flex;
  flex-direction: column;
  gap: 10px;
  padding: 14px;
  background: #ffffff;
  border: 1px solid #e2e8f0;
  border-radius: 10px;
}

.claim-top {
  display: flex;
  align-items: flex-start;
  justify-content: space-between;
  gap: 10px;
}

.claim-title {
  min-width: 0;
  font-size: 15px;
  font-weight: 600;
  line-height: 1.45;
  color: #0f172a;
  word-break: break-word;
}

.claim-status {
  flex-shrink: 0;
}

.claim-amount-row {
  display: flex;
  align-items: baseline;
  justify-content: space-between;
  gap: 10px;
  padding: 10px 12px;
  background: #f8fafc;
  border-radius: 8px;
}

.claim-amount-label {
  font-size: 12px;
  color: #64748b;
}

.claim-amount {
  font-size: 20px;
  font-weight: 700;
  line-height: 1.2;
  color: #1d4ed8;
  letter-spacing: 0;
}

.claim-meta {
  display: flex;
  flex-direction: column;
  gap: 6px;
}

.claim-meta-row {
  display: flex;
  align-items: flex-start;
  justify-content: space-between;
  gap: 12px;
  font-size: 12.5px;
  line-height: 1.5;
}

.claim-meta-label {
  flex-shrink: 0;
  color: #94a3b8;
}

.claim-meta-value {
  min-width: 0;
  color: #475569;
  text-align: right;
  word-break: break-all;
}

.claim-actions {
  display: flex;
  flex-wrap: wrap;
  gap: 8px;
  margin-top: 2px;
}

.claim-actions .el-button {
  flex: 1 0 calc(50% - 4px);
  width: auto;
  margin-left: 0;
}

@media (max-width: 768px) {
  .claims-card :deep(.el-card__body) {
    padding: 14px;
  }

  .claims-header {
    align-items: center;
    margin-bottom: 12px;
  }

  .claims-title {
    font-size: 17px;
  }

  .claims-actions {
    width: auto;
    margin-left: auto;
  }

  .claims-actions .el-button {
    flex: none;
    height: 36px;
  }
}
</style>
