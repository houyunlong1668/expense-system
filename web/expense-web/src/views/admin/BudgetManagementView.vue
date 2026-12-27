<script setup lang="ts">
import { computed, onMounted, ref } from 'vue'
import { ElMessage } from 'element-plus'
import request from '../../utils/request'
import { useIsMobile } from '../../utils/useIsMobile'
import { useUserStore } from '../../stores/user'
import type { BudgetOverview, DepartmentBudgetItem } from '../../types/api'

const userStore = useUserStore()
const isAdmin = computed(() => userStore.userInfo?.role === 'Admin')
const isMobile = useIsMobile()

function currentMonth(): string {
  const d = new Date()
  return `${d.getFullYear()}-${String(d.getMonth() + 1).padStart(2, '0')}`
}

const month = ref(currentMonth())
const overview = ref<BudgetOverview | null>(null)
const loading = ref(false)

function formatMoney(value: number | string | null | undefined): string {
  const n = Number(value || 0)
  return n.toLocaleString('zh-CN', { minimumFractionDigits: 2, maximumFractionDigits: 2 })
}

function rateColor(rate: number): string {
  if (rate >= 100) return '#f56c6c'
  if (rate >= 90) return '#e6a23c'
  if (rate >= 75) return '#409eff'
  return '#67c23a'
}

async function loadData() {
  loading.value = true
  try {
    const res = await request.get('/budgets', { params: { month: month.value } })
    overview.value = (res.data as { data: BudgetOverview }).data
  } catch {
    // 错误已由拦截器提示
  } finally {
    loading.value = false
  }
}

// ---------- 预算设置 / 调整 ----------
const dialogVisible = ref(false)
const saving = ref(false)
const form = ref<{
  departmentId: number
  departmentName: string
  budgetId: number | null
  budgetAmount: number | undefined
  usedAmount: number
}>({
  departmentId: 0,
  departmentName: '',
  budgetId: null,
  budgetAmount: 0,
  usedAmount: 0
})

function openEdit(row: DepartmentBudgetItem) {
  form.value = {
    departmentId: row.departmentId,
    departmentName: row.departmentName,
    budgetId: row.budgetId,
    budgetAmount: Number(row.budgetAmount || 0),
    usedAmount: Number(row.usedAmount || 0)
  }
  dialogVisible.value = true
}

async function handleSave() {
  const amount = form.value.budgetAmount
  if (amount === undefined || amount === null || Number.isNaN(Number(amount))) {
    ElMessage.warning('请输入有效的预算金额')
    return
  }
  if (Number(amount) < 0) {
    ElMessage.warning('预算金额不能为负数')
    return
  }
  if (Number(amount) < form.value.usedAmount) {
    ElMessage.warning(`预算金额不能低于当月已占用金额 ¥${formatMoney(form.value.usedAmount)}`)
    return
  }

  saving.value = true
  try {
    await request.put(
      `/budgets/${form.value.departmentId}`,
      { budgetAmount: Number(amount) },
      { params: { month: month.value } }
    )
    ElMessage.success(`${form.value.departmentName} ${month.value} 预算已保存`)
    dialogVisible.value = false
    await loadData()
  } catch {
    // 错误已由拦截器提示
  } finally {
    saving.value = false
  }
}

onMounted(loadData)
</script>

<template>
  <div>
    <el-alert
      v-if="!isAdmin"
      title="财务角色为只读视图"
      description="你可以查看各部门月度预算、已用额度、剩余额度与历史在途占用；如需调整预算额度，请由系统管理员操作。"
      type="info"
      :closable="false"
      show-icon
      style="margin-bottom: 16px"
    />
    <el-alert
      v-else
      title="预算维护规则"
      description="预算调整会校验不得低于当月已占用金额；报销提交时会按部门月度预算硬拦截超额申请，历史月份未办结单据仅作展示，不重复占用本月额度。"
      type="warning"
      :closable="false"
      show-icon
      style="margin-bottom: 16px"
    />

    <el-card shadow="never" class="toolbar-card">
      <div class="toolbar">
        <div>
          <div class="page-heading">部门月度预算执行</div>
          <div class="page-sub">已用额度实时聚合「审批中 / 待打款 / 已完成」报销单，口径与提交硬校验完全一致</div>
        </div>
        <div class="toolbar-actions">
          <el-date-picker
            v-model="month"
            type="month"
            value-format="YYYY-MM"
            format="YYYY 年 MM 月"
            :clearable="false"
            style="width: 160px"
            @change="loadData"
          />
          <el-button :loading="loading" @click="loadData">刷新</el-button>
        </div>
      </div>
    </el-card>

    <div class="summary-grid">
      <div class="summary-card summary-budget">
        <div class="summary-label">本月预算总额</div>
        <div class="summary-value">¥ {{ formatMoney(overview?.totalBudget) }}</div>
        <div class="summary-foot">{{ overview?.month || month }} · 共 {{ overview?.items.length || 0 }} 个部门</div>
      </div>
      <div class="summary-card summary-used">
        <div class="summary-label">本月已用额度</div>
        <div class="summary-value">¥ {{ formatMoney(overview?.totalUsed) }}</div>
        <div class="summary-foot">审批中 / 待打款 / 已完成 · 共 {{ overview?.items.reduce((s, i) => s + i.claimCount, 0) || 0 }} 笔</div>
      </div>
      <div class="summary-card summary-remaining">
        <div class="summary-label">本月剩余额度</div>
        <div class="summary-value" :class="{ negative: Number(overview?.totalRemaining || 0) < 0 }">
          ¥ {{ formatMoney(overview?.totalRemaining) }}
        </div>
        <div class="summary-foot">整体预算执行率 {{ Number(overview?.totalUsageRate || 0).toFixed(1) }}%</div>
      </div>
      <div class="summary-card summary-carry">
        <div class="summary-label">历史在途占用</div>
        <div class="summary-value">¥ {{ formatMoney(overview?.totalCarryoverAmount) }}</div>
        <div class="summary-foot">历史月份仍在审批/待打款 · {{ overview?.totalCarryoverCount || 0 }} 笔（不计入本月额度）</div>
      </div>
    </div>

    <el-card shadow="never">
      <div class="table-head">
        <span class="table-title">{{ month }} 各部门预算执行明细</span>
        <el-tag v-if="isAdmin" type="success" effect="plain">可维护</el-tag>
        <el-tag v-else type="info" effect="plain">只读</el-tag>
      </div>

      <!-- 手机/窄屏：卡片列表 -->
      <div v-if="isMobile" v-loading="loading" class="mobile-card-list">
        <el-empty
          v-if="!loading && (overview?.items.length || 0) === 0"
          :image-size="70"
          description="暂无部门预算数据"
        />
        <article v-for="row in overview?.items || []" :key="row.departmentId" class="mobile-card">
          <div class="mobile-card-head">
            <div class="mobile-card-title">
              {{ row.departmentName }}
              <span class="dept-code">{{ row.departmentCode }}</span>
            </div>
            <el-tag v-if="row.budgetId === null" type="info" size="small" effect="plain">未设置</el-tag>
            <el-tag v-else type="success" size="small" effect="plain">
              执行率 {{ Number(row.usageRate).toFixed(1) }}%
            </el-tag>
          </div>

          <div class="mobile-card-rows">
            <div class="mobile-card-row">
              <span>本月预算额度</span>
              <span v-if="row.budgetId !== null" class="money-text">¥ {{ formatMoney(row.budgetAmount) }}</span>
              <span v-else class="muted">未设置</span>
            </div>
            <div class="mobile-card-row">
              <span>本月已用</span>
              <span>
                <span class="used-text">¥ {{ formatMoney(row.usedAmount) }}</span>
                <span class="sub-text"> · {{ row.claimCount }} 笔占用</span>
              </span>
            </div>
            <div class="mobile-card-row">
              <span>本月剩余</span>
              <span class="money-text" :class="{ negative: Number(row.remainingAmount) < 0 }">
                ¥ {{ formatMoney(row.remainingAmount) }}
              </span>
            </div>
            <div class="mobile-card-row">
              <span>历史在途占用</span>
              <span v-if="row.carryoverCount > 0">
                <span class="carry-text">¥ {{ formatMoney(row.carryoverAmount) }}</span>
                <span class="sub-text"> · {{ row.carryoverCount }} 笔历史未结</span>
              </span>
              <span v-else class="muted">—</span>
            </div>
          </div>

          <div v-if="row.budgetId !== null" class="mobile-rate">
            <el-progress
              :percentage="Math.min(Number(row.usageRate), 100)"
              :color="rateColor(Number(row.usageRate))"
              :stroke-width="10"
              :show-text="false"
            />
            <div class="rate-text" :style="{ color: rateColor(Number(row.usageRate)) }">
              预算执行率 {{ Number(row.usageRate).toFixed(1) }}%
            </div>
          </div>

          <div class="mobile-card-actions">
            <el-button v-if="isAdmin" type="primary" plain size="small" @click="openEdit(row)">
              {{ row.budgetId === null ? '设置预算' : '调整预算' }}
            </el-button>
            <span v-else class="muted">只读</span>
          </div>
        </article>
      </div>

      <!-- 桌面端：表格视图 -->
      <el-table v-else :data="overview?.items || []" v-loading="loading" border stripe>
        <el-table-column label="部门" min-width="150">
          <template #default="{ row }">
            <div class="dept-cell">
              <span class="dept-name">{{ row.departmentName }}</span>
              <span class="dept-code">{{ row.departmentCode }}</span>
            </div>
          </template>
        </el-table-column>

        <el-table-column label="本月预算额度（元）" min-width="150" align="right">
          <template #default="{ row }">
            <template v-if="row.budgetId !== null">
              <span class="money-text">¥ {{ formatMoney(row.budgetAmount) }}</span>
            </template>
            <el-tag v-else type="info" effect="plain" size="small">未设置</el-tag>
          </template>
        </el-table-column>

        <el-table-column label="本月已用（元）" min-width="135" align="right">
          <template #default="{ row }">
            <span class="used-text">¥ {{ formatMoney(row.usedAmount) }}</span>
            <div class="sub-text">{{ row.claimCount }} 笔占用</div>
          </template>
        </el-table-column>

        <el-table-column label="本月剩余（元）" min-width="140" align="right">
          <template #default="{ row }">
            <span class="money-text" :class="{ negative: Number(row.remainingAmount) < 0 }">
              ¥ {{ formatMoney(row.remainingAmount) }}
            </span>
          </template>
        </el-table-column>

        <el-table-column label="预算执行率" min-width="190">
          <template #default="{ row }">
            <template v-if="row.budgetId !== null">
              <el-progress
                :percentage="Math.min(Number(row.usageRate), 100)"
                :color="rateColor(Number(row.usageRate))"
                :stroke-width="10"
                :show-text="false"
              />
              <div class="rate-text" :style="{ color: rateColor(Number(row.usageRate)) }">
                {{ Number(row.usageRate).toFixed(1) }}%
              </div>
            </template>
            <span v-else class="muted">—</span>
          </template>
        </el-table-column>

        <el-table-column min-width="160">
          <template #header>
            <span>历史在途占用</span>
            <el-tooltip content="以前月份提交、至今仍在审批中或待打款的单据金额。已占用原提交月预算，不会重复占用本月额度。" placement="top">
              <span class="help-dot">?</span>
            </el-tooltip>
          </template>
          <template #default="{ row }">
            <template v-if="row.carryoverCount > 0">
              <span class="carry-text">¥ {{ formatMoney(row.carryoverAmount) }}</span>
              <div class="sub-text">{{ row.carryoverCount }} 笔历史未结</div>
            </template>
            <span v-else class="muted">—</span>
          </template>
        </el-table-column>

        <el-table-column v-if="isAdmin" label="操作" width="110" fixed="right" align="center">
          <template #default="{ row }">
            <el-button type="primary" link @click="openEdit(row)">
              {{ row.budgetId === null ? '设置预算' : '调整预算' }}
            </el-button>
          </template>
        </el-table-column>
        <el-table-column v-else label="操作" width="90" fixed="right" align="center">
          <template #default>
            <span class="muted">只读</span>
          </template>
        </el-table-column>

        <template #empty>
          <el-empty description="暂无部门预算数据" />
        </template>
      </el-table>
    </el-card>

    <el-dialog
      v-model="dialogVisible"
      :title="form.budgetId === null ? '设置部门预算' : '调整部门预算'"
      width="480px"
      :close-on-click-modal="false"
    >
      <div class="dialog-dept">
        <span class="dept-name">{{ form.departmentName }}</span>
        <el-tag size="small" effect="plain">{{ month }}</el-tag>
      </div>
      <el-form label-position="top">
        <el-form-item label="当月已占用金额">
          <div class="dialog-used">
            <b>¥ {{ formatMoney(form.usedAmount) }}</b>
            <span class="hint">预算额度下调时不得低于该金额</span>
          </div>
        </el-form-item>
        <el-form-item label="月度预算额度（元）" required>
          <el-input-number
            v-model="form.budgetAmount"
            :min="0"
            :max="999999999999.99"
            :precision="2"
            :step="1000"
            controls-position="right"
            style="width: 100%"
          />
        </el-form-item>
      </el-form>
      <template #footer>
        <el-button :disabled="saving" @click="dialogVisible = false">取消</el-button>
        <el-button type="primary" :loading="saving" @click="handleSave">保存预算</el-button>
      </template>
    </el-dialog>
  </div>
</template>

<style scoped>
.toolbar-card {
  margin-bottom: 16px;
  border-radius: 8px;
}

.toolbar {
  display: flex;
  justify-content: space-between;
  align-items: center;
  gap: 16px;
  flex-wrap: wrap;
}

.page-heading {
  font-size: 17px;
  font-weight: 600;
  color: #303133;
  margin-bottom: 6px;
}

.page-sub {
  font-size: 13px;
  color: #909399;
}

.toolbar-actions {
  display: flex;
  align-items: center;
  gap: 10px;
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
  padding: 18px 20px;
  border-left: 4px solid #409eff;
  box-shadow: 0 1px 4px rgba(0, 0, 0, 0.05);
}

.summary-budget {
  border-left-color: #409eff;
}

.summary-used {
  border-left-color: #e6a23c;
}

.summary-remaining {
  border-left-color: #67c23a;
}

.summary-carry {
  border-left-color: #909399;
}

.summary-label {
  font-size: 13px;
  color: #909399;
  margin-bottom: 8px;
}

.summary-value {
  font-size: 23px;
  font-weight: 700;
  color: #303133;
  line-height: 1.3;
  word-break: break-all;
}

.summary-foot {
  margin-top: 8px;
  font-size: 12px;
  color: #909399;
  line-height: 1.5;
}

.negative {
  color: #f56c6c !important;
}

.table-head {
  display: flex;
  align-items: center;
  gap: 10px;
  margin-bottom: 14px;
  flex-wrap: wrap;
}

.table-title {
  font-size: 15px;
  font-weight: 600;
}

.dept-cell {
  display: flex;
  align-items: center;
  gap: 8px;
}

.dept-name {
  font-weight: 600;
  color: #303133;
}

.dept-code {
  font-size: 12px;
  color: #909399;
  background: #f4f4f5;
  border-radius: 4px;
  padding: 1px 6px;
}

.money-text {
  font-weight: 500;
  color: #303133;
}

.used-text {
  font-weight: 600;
  color: #e6a23c;
}

.carry-text {
  color: #606266;
}

.sub-text {
  font-size: 12px;
  color: #909399;
  margin-top: 2px;
}

.rate-text {
  font-size: 12px;
  font-weight: 600;
  margin-top: 4px;
}

.muted {
  color: #c0c4cc;
}

.help-dot {
  display: inline-flex;
  align-items: center;
  justify-content: center;
  width: 15px;
  height: 15px;
  border-radius: 50%;
  background: #e4e7ed;
  color: #909399;
  font-size: 11px;
  margin-left: 4px;
  cursor: help;
}

.dialog-dept {
  display: flex;
  align-items: center;
  gap: 8px;
  margin-bottom: 16px;
}

.dialog-used {
  display: flex;
  align-items: baseline;
  gap: 10px;
  flex-wrap: wrap;
}

.dialog-used b {
  color: #e6a23c;
  font-size: 16px;
}

.hint {
  font-size: 12px;
  color: #909399;
}

.mobile-rate {
  display: flex;
  flex-direction: column;
  gap: 4px;
}

@media (max-width: 520px) {
  .summary-grid {
    grid-template-columns: 1fr;
  }

  .toolbar-actions {
    width: 100%;
  }

  .toolbar-actions :deep(.el-date-editor.el-input) {
    flex: 1;
    width: auto !important;
  }
}
</style>
