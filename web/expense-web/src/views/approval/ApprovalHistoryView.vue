<script setup lang="ts">
import { computed, onMounted, ref, watch } from 'vue'
import { useRouter } from 'vue-router'
import request from '../../utils/request'
import { formatDateTime } from '../../utils/format'
import { useIsMobile } from '../../utils/useIsMobile'
import { usePagination } from '../../utils/usePagination'
import type { ApprovalHistoryItem } from '../../types/api'

const router = useRouter()
const isMobile = useIsMobile()
const list = ref<ApprovalHistoryItem[]>([])
const loading = ref(false)
const actionFilter = ref('all')

const filteredList = computed(() =>
  actionFilter.value === 'all' ? list.value : list.value.filter((i) => i.action === actionFilter.value)
)

const { page, total, paged: pagedList, pageSize } = usePagination(filteredList, 10)
watch(actionFilter, () => {
  page.value = 1
})

function claimTagType(status: string) {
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

async function loadData() {
  loading.value = true
  try {
    const res = await request.get('/approvals/history')
    list.value = (res.data as { data: ApprovalHistoryItem[] }).data
  } catch {
    // 错误已由拦截器提示
  } finally {
    loading.value = false
  }
}

onMounted(loadData)
</script>

<template>
  <el-card>
    <div class="history-head">
      <div>
        <span class="history-title">我参与的审批记录（共 {{ filteredList.length }} 条）</span>
        <div class="history-sub">按审批轮次（Round）留痕，驳回后重新提交的历史记录也会完整保留</div>
      </div>
      <div class="history-toolbar">
        <el-radio-group v-model="actionFilter" size="small">
          <el-radio-button value="all">全部</el-radio-button>
          <el-radio-button value="Approved">仅同意</el-radio-button>
          <el-radio-button value="Rejected">仅驳回</el-radio-button>
        </el-radio-group>
        <el-button @click="loadData">刷新</el-button>
      </div>
    </div>

    <!-- 手机/窄屏：卡片列表 -->
    <div v-if="isMobile" v-loading="loading" class="mobile-card-list">
      <el-empty
        v-if="!loading && pagedList.length === 0"
        :image-size="70"
        description="您还没有处理过审批任务"
      />
      <article v-for="row in pagedList" :key="row.id" class="mobile-card">
        <div class="mobile-card-head">
          <div class="mobile-card-title">{{ row.title }}</div>
          <el-tag :type="claimTagType(row.claimStatus)" size="small" effect="plain">{{ row.claimStatusLabel }}</el-tag>
        </div>

        <div class="mobile-card-amount-row">
          <span class="mobile-card-amount-label">报销金额</span>
          <span class="mobile-card-amount">¥ {{ Number(row.totalAmount).toFixed(2) }}</span>
        </div>

        <div class="mobile-card-rows">
          <div class="mobile-card-row">
            <span>报销单号</span>
            <span>{{ row.claimNo }}</span>
          </div>
          <div class="mobile-card-row">
            <span>申请人</span>
            <span>{{ row.applicantName }} · {{ row.departmentName }}</span>
          </div>
          <div class="mobile-card-row">
            <span>轮次 / 节点</span>
            <span>第 {{ row.round }} 轮 · 第 {{ row.stepNo }} 级</span>
          </div>
          <div class="mobile-card-row">
            <span>我的处理</span>
            <span>
              <el-tag :type="row.action === 'Approved' ? 'success' : 'danger'" size="small">{{ row.actionLabel }}</el-tag>
            </span>
          </div>
          <div class="mobile-card-row">
            <span>处理时间</span>
            <span>{{ formatDateTime(row.createdAt) }}</span>
          </div>
        </div>

        <div class="mobile-card-block">
          <span class="mobile-card-block-label">我的审批意见</span>
          <span class="mobile-card-block-text">{{ row.comment || '无' }}</span>
        </div>

        <div class="mobile-card-actions">
          <el-button size="small" type="primary" plain @click="router.push(`/claims/detail/${row.claimId}`)">
            查看详情
          </el-button>
        </div>
      </article>
    </div>

    <!-- 桌面端：表格视图 -->
    <el-table v-else :data="pagedList" v-loading="loading" border stripe>
      <el-table-column prop="claimNo" label="报销单号" width="160" />
      <el-table-column prop="title" label="报销事由" min-width="160" show-overflow-tooltip />
      <el-table-column prop="applicantName" label="申请人" width="100" />
      <el-table-column prop="departmentName" label="部门" width="100" />
      <el-table-column label="金额（元）" width="120" align="right">
        <template #default="{ row }">¥ {{ Number(row.totalAmount).toFixed(2) }}</template>
      </el-table-column>
      <el-table-column label="轮次/节点" width="120" align="center">
        <template #default="{ row }">第 {{ row.round }} 轮 · 第 {{ row.stepNo }} 级</template>
      </el-table-column>
      <el-table-column label="我的处理" width="90" align="center">
        <template #default="{ row }">
          <el-tag :type="row.action === 'Approved' ? 'success' : 'danger'" size="small">{{ row.actionLabel }}</el-tag>
        </template>
      </el-table-column>
      <el-table-column prop="comment" label="我的审批意见" min-width="160" show-overflow-tooltip />
      <el-table-column label="处理时间" width="170">
        <template #default="{ row }">{{ formatDateTime(row.createdAt) }}</template>
      </el-table-column>
      <el-table-column label="单据当前状态" width="120" align="center">
        <template #default="{ row }">
          <el-tag :type="claimTagType(row.claimStatus)" size="small" effect="plain">{{ row.claimStatusLabel }}</el-tag>
        </template>
      </el-table-column>
      <el-table-column label="操作" width="100" fixed="right" align="center">
        <template #default="{ row }">
          <el-button link type="primary" @click="router.push(`/claims/detail/${row.claimId}`)">查看详情</el-button>
        </template>
      </el-table-column>
      <template #empty>
        <el-empty description="您还没有处理过审批任务" />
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
.history-head {
  display: flex;
  justify-content: space-between;
  align-items: center;
  gap: 12px;
  flex-wrap: wrap;
  margin-bottom: 16px;
}

.history-title {
  font-weight: 600;
  font-size: 15px;
}

.history-sub {
  margin-top: 4px;
  font-size: 12px;
  color: #909399;
  line-height: 1.5;
}

.history-toolbar {
  display: flex;
  align-items: center;
  gap: 10px;
  flex-wrap: wrap;
}

.pagination-bar {
  display: flex;
  justify-content: center;
  margin-top: 16px;
}

@media (max-width: 520px) {
  .history-toolbar {
    width: 100%;
  }

  .history-toolbar :deep(.el-radio-group) {
    display: flex;
    flex: 1 1 100%;
  }

  .history-toolbar :deep(.el-radio-button) {
    flex: 1;
  }

  .history-toolbar :deep(.el-radio-button__inner) {
    width: 100%;
  }

  .history-toolbar .el-button {
    width: 100%;
  }
}
</style>
