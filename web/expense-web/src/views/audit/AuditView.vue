<script setup lang="ts">
import { computed, onMounted, ref, watch } from 'vue'
import { useRouter } from 'vue-router'
import { ElMessage } from 'element-plus'
import request from '../../utils/request'
import { formatDateTime } from '../../utils/format'
import { useIsMobile } from '../../utils/useIsMobile'
import { usePagination } from '../../utils/usePagination'
import type { AuditClaim } from '../../types/api'

type AuditTab = 'pending' | 'passed' | 'rejected' | 'all'

const router = useRouter()
const isMobile = useIsMobile()
const list = ref<AuditClaim[]>([])
const loading = ref(false)
const activeTab = ref<AuditTab>('pending')

async function loadData() {
  loading.value = true
  try {
    const res = await request.get('/audits/claims')
    list.value = (res.data as { data: AuditClaim[] }).data
  } catch {
    // 错误已由拦截器提示
  } finally {
    loading.value = false
  }
}

function formatMoney(value: number | string | null | undefined): string {
  return Number(value || 0).toLocaleString('zh-CN', { minimumFractionDigits: 2, maximumFractionDigits: 2 })
}

const counts = computed(() => ({
  pending: list.value.filter((i) => i.auditStatus === 'Pending').length,
  passed: list.value.filter((i) => i.auditStatus === 'Passed').length,
  rejected: list.value.filter((i) => i.auditStatus === 'Rejected').length
}))

const totalAmount = computed(() => list.value.reduce((sum, i) => sum + Number(i.totalAmount || 0), 0))

const filteredList = computed(() => {
  if (activeTab.value === 'all') return list.value
  const targetStatus = activeTab.value === 'pending' ? 'Pending' : activeTab.value === 'passed' ? 'Passed' : 'Rejected'
  return list.value.filter((i) => i.auditStatus === targetStatus)
})

const { page, total, paged: pagedList, pageSize } = usePagination(filteredList, 10)
watch(activeTab, () => {
  page.value = 1
})

function auditTagType(auditStatus: string): 'warning' | 'success' | 'danger' | 'info' {
  if (auditStatus === 'Pending') return 'warning'
  if (auditStatus === 'Passed') return 'success'
  if (auditStatus === 'Rejected') return 'danger'
  return 'info'
}

// ---------- 稽核弹窗 ----------
const dialogVisible = ref(false)
const saving = ref(false)
const target = ref<AuditClaim | null>(null)
const form = ref<{
  result: 'Passed' | 'Rejected'
  comment: string
}>({
  result: 'Passed',
  comment: ''
})

function openAudit(row: AuditClaim) {
  target.value = row
  form.value = { result: 'Passed', comment: '' }
  dialogVisible.value = true
}

async function handleSubmit() {
  if (!target.value) return
  const comment = form.value.comment.trim()
  if (form.value.result === 'Rejected' && !comment) {
    ElMessage.warning('认定造假驳回时必须填写具体稽核意见（说明造假情形与依据）')
    return
  }
  if (comment.length > 500) {
    ElMessage.warning('稽核意见不能超过 500 字')
    return
  }

  saving.value = true
  try {
    await request.post(`/audits/${target.value.id}`, {
      result: form.value.result,
      comment,
      version: target.value.version
    })
    ElMessage.success(
      form.value.result === 'Passed'
        ? `单号 ${target.value.claimNo} 稽核通过，已追加审计留痕`
        : `单号 ${target.value.claimNo} 已认定造假并驳回，转入「已稽核驳回」终态`
    )
    dialogVisible.value = false
    activeTab.value = form.value.result === 'Passed' ? 'passed' : 'rejected'
    await loadData()
  } catch {
    // 错误已由拦截器提示；可能发生版本冲突，刷新列表保持最新
    await loadData()
  } finally {
    saving.value = false
  }
}

onMounted(loadData)
</script>

<template>
  <div>
    <el-alert
      title="事后稽核（已打款单据仍需审查）"
      description="报销成功不等于终局：财务或系统管理员可对已归档单据开展事后抽查。稽核通过 → 追加审计记录，归档继续有效；认定造假 → 填写具体意见并驳回，单据转为「已稽核驳回」终态：不可修改或重提，预算占用释放但发票号继续锁定防止重复报销，从统计报表剔除，并通知申请人及财务配合追回已付款项。"
      type="warning"
      :closable="false"
      show-icon
      style="margin-bottom: 16px"
    />

    <div class="summary-grid">
      <div class="summary-card card-orange">
        <div class="summary-label">待稽核单据</div>
        <div class="summary-value">{{ counts.pending }}<span class="unit">笔</span></div>
        <div class="summary-foot">已完成打款、尚未进行事后稽核</div>
      </div>
      <div class="summary-card card-green">
        <div class="summary-label">已稽核通过</div>
        <div class="summary-value">{{ counts.passed }}<span class="unit">笔</span></div>
        <div class="summary-foot">保留已完成状态，审计记录永久留痕</div>
      </div>
      <div class="summary-card card-red">
        <div class="summary-label">造假驳回</div>
        <div class="summary-value">{{ counts.rejected }}<span class="unit">笔</span></div>
        <div class="summary-foot">已稽核驳回终态，预算释放、发票锁定</div>
      </div>
      <div class="summary-card card-blue">
        <div class="summary-label">纳入稽核范围金额</div>
        <div class="summary-value">¥ {{ formatMoney(totalAmount) }}</div>
        <div class="summary-foot">已归档与已稽核驳回单据金额合计</div>
      </div>
    </div>

    <el-card shadow="never">
      <div class="table-head">
        <div>
          <div class="table-title">已归档单据稽核清单（共 {{ list.length }} 笔）</div>
          <div class="table-sub">待稽核优先展示；每张已完成单据只能稽核一次，结论与意见不能篡改</div>
        </div>
        <div class="toolbar-right">
          <el-radio-group v-model="activeTab">
            <el-radio-button value="pending">待稽核 {{ counts.pending }}</el-radio-button>
            <el-radio-button value="passed">已通过 {{ counts.passed }}</el-radio-button>
            <el-radio-button value="rejected">造假驳回 {{ counts.rejected }}</el-radio-button>
            <el-radio-button value="all">全部 {{ list.length }}</el-radio-button>
          </el-radio-group>
          <el-button :loading="loading" @click="loadData">刷新</el-button>
        </div>
      </div>

      <!-- 手机/窄屏：卡片列表 -->
      <div v-if="isMobile" v-loading="loading" class="mobile-card-list">
        <el-empty
          v-if="!loading && pagedList.length === 0"
          :image-size="70"
          :description="activeTab === 'pending' ? '当前没有待稽核的已归档单据' : '当前分类下没有单据'"
        />
        <article v-for="row in pagedList" :key="row.id" class="mobile-card">
          <div class="mobile-card-head">
            <div class="mobile-card-title">{{ row.title }}</div>
            <el-tag :type="auditTagType(row.auditStatus)" size="small" effect="plain">{{ row.auditStatusLabel }}</el-tag>
          </div>

          <div class="mobile-card-amount-row">
            <span class="mobile-card-amount-label">报销金额</span>
            <span class="mobile-card-amount">¥ {{ formatMoney(row.totalAmount) }}</span>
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
              <span>单据状态</span>
              <span>{{ row.claimStatusLabel }}</span>
            </div>
            <div class="mobile-card-row">
              <span>归档时间</span>
              <span>{{ formatDateTime(row.completedAt) }}</span>
            </div>
          </div>

          <div v-if="row.auditComment" class="mobile-card-block">
            <span class="mobile-card-block-label">稽核意见 / 稽核人</span>
            <span class="mobile-card-block-text">{{ row.auditComment }}</span>
            <span v-if="row.auditorName" class="audit-meta">{{ row.auditorName }} · {{ formatDateTime(row.auditedAt) }}</span>
          </div>

          <div class="mobile-card-actions">
            <el-button v-if="row.auditStatus === 'Pending'" type="primary" size="small" @click="openAudit(row)">
              开始稽核
            </el-button>
            <el-button type="primary" plain size="small" @click="router.push(`/claims/detail/${row.id}`)">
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
          <template #default="{ row }">
            <b class="amount-text">¥ {{ formatMoney(row.totalAmount) }}</b>
          </template>
        </el-table-column>
        <el-table-column label="归档时间" width="170">
          <template #default="{ row }">{{ formatDateTime(row.completedAt) }}</template>
        </el-table-column>
        <el-table-column label="稽核状态" width="110" align="center">
          <template #default="{ row }">
            <el-tag :type="auditTagType(row.auditStatus)" size="small" effect="plain">{{ row.auditStatusLabel }}</el-tag>
          </template>
        </el-table-column>
        <el-table-column label="稽核意见 / 稽核人" min-width="220">
          <template #default="{ row }">
            <template v-if="row.auditComment">
              <div class="audit-comment">{{ row.auditComment }}</div>
              <div v-if="row.auditorName" class="audit-meta">{{ row.auditorName }} · {{ formatDateTime(row.auditedAt) }}</div>
            </template>
            <span v-else class="muted">—</span>
          </template>
        </el-table-column>
        <el-table-column label="操作" width="170" align="center" fixed="right">
          <template #default="{ row }">
            <el-button v-if="row.auditStatus === 'Pending'" type="primary" size="small" @click="openAudit(row)">开始稽核</el-button>
            <el-button type="primary" link @click="router.push(`/claims/detail/${row.id}`)">查看详情</el-button>
          </template>
        </el-table-column>

        <template #empty>
          <el-empty :description="activeTab === 'pending' ? '当前没有待稽核的已归档单据' : '当前分类下没有单据'" />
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

    <el-dialog
      v-model="dialogVisible"
      title="事后稽核"
      width="580px"
      :close-on-click-modal="false"
    >
      <template v-if="target">
        <div class="audit-target">
          <div class="target-head">
            <span class="target-title">{{ target.title }}</span>
            <el-tag type="success" size="small" effect="plain">{{ target.claimStatusLabel }}</el-tag>
          </div>
          <div class="target-meta">
            <span>单号 {{ target.claimNo }}</span>
            <span>{{ target.applicantName }} · {{ target.departmentName }}</span>
            <b class="amount-text">¥ {{ formatMoney(target.totalAmount) }}</b>
          </div>
          <div class="target-meta">
            <span>归档时间：{{ formatDateTime(target.completedAt) }}</span>
            <span>预算月份：{{ target.budgetMonth || '-' }}</span>
          </div>
        </div>

        <el-form label-position="top">
          <el-form-item label="稽核结论" required>
            <el-radio-group v-model="form.result" class="result-group">
              <el-radio value="Passed" border>稽核通过（保留归档并留痕）</el-radio>
              <el-radio value="Rejected" border>认定造假，驳回并追回</el-radio>
            </el-radio-group>
          </el-form-item>

          <el-alert
            v-if="form.result === 'Rejected'"
            title="驳回后果"
            description="单据转为终态「已稽核驳回」且不可修改/重提；预算占用立即释放，发票号继续锁定防止重复报销，统计报表不再计入该单据；申请人收到通知，财务收到追回提醒。请确保已掌握造假依据。"
            type="warning"
            :closable="false"
            show-icon
            style="margin-bottom: 14px"
          />
          <el-alert
            v-else
            title="通过后果"
            description="单据保持「已完成」并继续计入预算执行与统计报表；仅追加一条事后稽核审计记录并通知申请人。"
            type="success"
            :closable="false"
            show-icon
            style="margin-bottom: 14px"
          />

          <el-form-item :label="form.result === 'Rejected' ? '造假情形与稽核意见（必填）' : '稽核意见（选填）'" :required="form.result === 'Rejected'">
            <el-input
              v-model="form.comment"
              type="textarea"
              :rows="4"
              maxlength="500"
              show-word-limit
              :placeholder="form.result === 'Rejected'
                ? '请写明认定造假的事实、依据与追回要求（1~500 字）'
                : '可填写抽查情况或补充说明（不超过 500 字）'"
            />
          </el-form-item>
        </el-form>
      </template>

      <template #footer>
        <el-button :disabled="saving" @click="dialogVisible = false">取消</el-button>
        <el-button
          :type="form.result === 'Rejected' ? 'danger' : 'primary'"
          :loading="saving"
          @click="handleSubmit"
        >
          {{ form.result === 'Rejected' ? '确认认定造假并驳回' : '确认稽核通过' }}
        </el-button>
      </template>
    </el-dialog>
  </div>
</template>

<style scoped>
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

.card-orange { border-left-color: #e6a23c; }
.card-green { border-left-color: #67c23a; }
.card-red { border-left-color: #f56c6c; }
.card-blue { border-left-color: #409eff; }

.summary-label {
  font-size: 13px;
  color: #909399;
  margin-bottom: 6px;
}

.summary-value {
  font-size: 24px;
  font-weight: 700;
  color: #303133;
  line-height: 1.35;
  word-break: break-all;
}

.unit {
  font-size: 13px;
  font-weight: 400;
  color: #909399;
  margin-left: 4px;
}

.summary-foot {
  margin-top: 6px;
  font-size: 12px;
  color: #909399;
  line-height: 1.5;
}

.table-head {
  display: flex;
  justify-content: space-between;
  align-items: flex-start;
  gap: 14px;
  margin-bottom: 14px;
  flex-wrap: wrap;
}

.toolbar-right {
  display: flex;
  align-items: center;
  gap: 10px;
  flex-wrap: wrap;
}

.table-title {
  font-size: 15px;
  font-weight: 600;
  color: #303133;
}

.table-sub {
  margin-top: 4px;
  font-size: 12px;
  color: #909399;
}

.amount-text {
  color: #f56c6c;
}

.audit-comment {
  font-size: 12px;
  color: #303133;
  line-height: 1.55;
  white-space: normal;
  word-break: break-word;
}

.audit-meta {
  font-size: 11px;
  color: #909399;
  margin-top: 4px;
}

.muted {
  color: #c0c4cc;
}

.audit-target {
  border: 1px solid #ebeef5;
  background: #fafcff;
  border-radius: 8px;
  padding: 12px 14px;
  margin-bottom: 16px;
}

.target-head {
  display: flex;
  justify-content: space-between;
  align-items: center;
  gap: 10px;
  margin-bottom: 8px;
}

.target-title {
  font-size: 15px;
  font-weight: 600;
  color: #303133;
}

.target-meta {
  display: flex;
  align-items: center;
  gap: 12px;
  flex-wrap: wrap;
  font-size: 12px;
  color: #606266;
  margin-top: 4px;
}

.target-meta .amount-text {
  margin-left: auto;
}

.result-group {
  display: flex;
  gap: 12px;
  flex-wrap: wrap;
}

:deep(.result-group .el-radio) {
  margin-right: 0;
}

.pagination-bar {
  display: flex;
  justify-content: center;
  margin-top: 16px;
}

@media (max-width: 520px) {
  .summary-grid {
    grid-template-columns: 1fr;
  }

  .toolbar-right {
    width: 100%;
  }

  .toolbar-right :deep(.el-radio-group) {
    display: flex;
    flex-wrap: wrap;
    width: 100%;
  }

  .toolbar-right :deep(.el-radio-button) {
    flex: 1 1 calc(50% - 4px);
  }

  .toolbar-right :deep(.el-radio-button__inner) {
    width: 100%;
  }

  .toolbar-right .el-button {
    width: 100%;
  }
}
</style>
