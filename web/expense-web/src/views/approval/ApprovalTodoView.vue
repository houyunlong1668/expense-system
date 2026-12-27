<script setup lang="ts">
import { onMounted, ref } from 'vue'
import { useRouter } from 'vue-router'
import request from '../../utils/request'
import { formatDateTime } from '../../utils/format'
import { useIsMobile } from '../../utils/useIsMobile'
import ClaimSummaryCard from '../../components/ClaimSummaryCard.vue'
import type { ClaimSummary } from '../../types/api'

const router = useRouter()
const isMobile = useIsMobile()
const list = ref<ClaimSummary[]>([])
const loading = ref(false)

async function loadData() {
  loading.value = true
  try {
    const res = await request.get('/approvals/todo')
    list.value = (res.data as { data: ClaimSummary[] }).data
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
    <div class="list-head">
      <div>
        <span class="list-title">我的审批待办（共 {{ list.length }} 条）</span>
        <div class="list-sub">
          仅显示当前节点角色与您一致、且非您本人申请的单据；部门主管仅见本部门单据
        </div>
      </div>
      <el-button @click="loadData">刷新</el-button>
    </div>

    <!-- 手机/窄屏：卡片列表，避免宽表格横向滚动 -->
    <div v-if="isMobile" v-loading="loading" class="mobile-card-list">
      <el-empty
        v-if="!loading && list.length === 0"
        :image-size="70"
        description="当前没有需要您审批的待办事项"
      />
      <ClaimSummaryCard v-for="row in list" :key="row.id" :claim="row">
        <template #actions>
          <el-button type="primary" size="small" @click="router.push(`/claims/detail/${row.id}`)">
            查看并审批
          </el-button>
        </template>
      </ClaimSummaryCard>
    </div>

    <!-- 桌面端：表格视图 -->
    <el-table v-else :data="list" v-loading="loading" border stripe>
      <el-table-column prop="claimNo" label="报销单号" width="160" />
      <el-table-column prop="title" label="报销事由" min-width="180" show-overflow-tooltip />
      <el-table-column prop="applicantName" label="申请人" width="110" />
      <el-table-column prop="departmentName" label="所属部门" width="110" />
      <el-table-column label="报销金额（元）" width="130" align="right">
        <template #default="{ row }">
          <b style="color: #f56c6c">¥ {{ Number(row.totalAmount).toFixed(2) }}</b>
        </template>
      </el-table-column>
      <el-table-column label="节点/轮次" width="140" align="center">
        <template #default="{ row }">第 {{ row.currentStep }} 级 · 第 {{ row.currentRound }} 轮</template>
      </el-table-column>
      <el-table-column label="提交时间" width="170">
        <template #default="{ row }">{{ formatDateTime(row.submittedAt || row.createdAt) }}</template>
      </el-table-column>
      <el-table-column label="操作" width="120" fixed="right" align="center">
        <template #default="{ row }">
          <el-button type="primary" size="small" @click="router.push(`/claims/detail/${row.id}`)">查看并审批</el-button>
        </template>
      </el-table-column>
      <template #empty>
        <el-empty description="当前没有需要您审批的待办事项" />
      </template>
    </el-table>
  </el-card>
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

.list-sub {
  margin-top: 4px;
  font-size: 12px;
  color: #909399;
  line-height: 1.5;
}

@media (max-width: 520px) {
  .list-head .el-button {
    width: 100%;
  }
}
</style>
