<script setup lang="ts">
import { computed, onMounted, ref } from 'vue'
import { ElMessage, ElMessageBox } from 'element-plus'
import request from '../../utils/request'
import { useIsMobile } from '../../utils/useIsMobile'
import type { ApprovalRuleGroup, RuleGroupPayload } from '../../types/api'

const roleOptions = [
  { value: 'DeptManager', label: '部门主管' },
  { value: 'Finance', label: '财务' },
  { value: 'Leader', label: '分管领导' }
]

const isMobile = useIsMobile()
const rules = ref<ApprovalRuleGroup[]>([])
const loading = ref(false)

function formatMoney(value: number | null | undefined): string {
  return Number(value || 0).toLocaleString('zh-CN', { minimumFractionDigits: 2, maximumFractionDigits: 2 })
}

function formatInterval(rule: ApprovalRuleGroup): string {
  return `[${formatMoney(rule.minAmount)}, ${rule.maxAmount === null ? '+∞' : formatMoney(rule.maxAmount)})`
}

function roleLabel(role: string): string {
  return roleOptions.find((r) => r.value === role)?.label || role
}

// 启用规则连续覆盖检查（后端保证启用规则不重叠，这里检查是否存在未覆盖的金额区间）
const coverage = computed(() => {
  const enabled = rules.value
    .filter((r) => r.isEnabled)
    .sort((a, b) => Number(a.minAmount) - Number(b.minAmount))

  if (enabled.length === 0) {
    return { ok: false, message: '当前没有启用的审批规则，所有报销单提交都会被拒绝，请至少启用一条覆盖全金额区间的规则。' }
  }

  const gaps: string[] = []
  let cursor: number | null = 0
  for (const rule of enabled) {
    if (cursor !== null && Number(rule.minAmount) > cursor) {
      gaps.push(`[${formatMoney(cursor)}, ${formatMoney(rule.minAmount)})`)
    }
    if (rule.maxAmount === null) {
      cursor = null
      break
    }
    cursor = rule.maxAmount
  }
  if (cursor !== null) gaps.push(`[${formatMoney(cursor)}, +∞)`)

  return gaps.length > 0
    ? { ok: false, message: `启用规则存在金额未覆盖区间：${gaps.join('、')}，落入这些金额的报销单提交时会被拒绝。` }
    : { ok: true, message: '启用规则已连续覆盖 [0, +∞)，任意金额的报销单都能匹配到审批链。' }
})

async function loadData() {
  loading.value = true
  try {
    const res = await request.get('/admin/rules')
    rules.value = (res.data as { data: ApprovalRuleGroup[] }).data
  } catch {
    // 错误已由拦截器提示
  } finally {
    loading.value = false
  }
}

// ---------- 新建 / 编辑 ----------
const dialogVisible = ref(false)
const saving = ref(false)
const editingId = ref<number | null>(null)
const form = ref<{
  name: string
  minAmount: number
  maxAmount: number
  unlimited: boolean
  priority: number
  isEnabled: boolean
  steps: Array<{ approverRole: string }>
}>({
  name: '',
  minAmount: 0,
  maxAmount: 1000,
  unlimited: false,
  priority: 1,
  isEnabled: true,
  steps: [{ approverRole: 'DeptManager' }]
})

function openCreate() {
  editingId.value = null
  form.value = {
    name: '',
    minAmount: 0,
    maxAmount: 1000,
    unlimited: false,
    priority: 1,
    isEnabled: true,
    steps: [{ approverRole: 'DeptManager' }]
  }
  dialogVisible.value = true
}

function openEdit(row: ApprovalRuleGroup) {
  editingId.value = row.id
  form.value = {
    name: row.name,
    minAmount: Number(row.minAmount),
    maxAmount: row.maxAmount === null ? 0 : Number(row.maxAmount),
    unlimited: row.maxAmount === null,
    priority: row.priority,
    isEnabled: row.isEnabled,
    steps: [...row.steps]
      .sort((a, b) => a.stepNo - b.stepNo)
      .map((s) => ({ approverRole: s.approverRole }))
  }
  dialogVisible.value = true
}

function addStep() {
  if (form.value.steps.length >= 8) {
    ElMessage.warning('审批步骤最多配置 8 级')
    return
  }
  form.value.steps.push({ approverRole: 'Finance' })
}

function removeStep(index: number) {
  if (form.value.steps.length <= 1) return
  form.value.steps.splice(index, 1)
}

function moveStep(index: number, delta: number) {
  const target = index + delta
  if (target < 0 || target >= form.value.steps.length) return
  const list = form.value.steps
  ;[list[index], list[target]] = [list[target], list[index]]
}

async function handleSave() {
  const name = form.value.name.trim()
  if (!name) {
    ElMessage.warning('请填写规则组名称')
    return
  }
  if (form.value.minAmount < 0) {
    ElMessage.warning('最低金额不能为负数')
    return
  }
  if (!form.value.unlimited && Number(form.value.maxAmount) <= Number(form.value.minAmount)) {
    ElMessage.warning('最高金额必须大于最低金额（区间左闭右开）')
    return
  }
  if (form.value.steps.length === 0) {
    ElMessage.warning('至少配置 1 个审批步骤')
    return
  }
  if (form.value.steps.some((s) => !s.approverRole)) {
    ElMessage.warning('请为每一级选择审批角色')
    return
  }

  const payload: RuleGroupPayload = {
    name,
    minAmount: Number(form.value.minAmount),
    maxAmount: form.value.unlimited ? null : Number(form.value.maxAmount),
    priority: Number(form.value.priority),
    isEnabled: form.value.isEnabled,
    steps: form.value.steps.map((s, idx) => ({ stepNo: idx + 1, approverRole: s.approverRole }))
  }

  saving.value = true
  try {
    if (editingId.value === null) {
      await request.post('/admin/rules', payload)
      ElMessage.success('审批规则已创建')
    } else {
      await request.put(`/admin/rules/${editingId.value}`, payload)
      ElMessage.success('审批规则已保存')
    }
    dialogVisible.value = false
    await loadData()
  } catch {
    // 错误已由拦截器提示（含区间重叠等具体原因）
  } finally {
    saving.value = false
  }
}

async function handleDelete(row: ApprovalRuleGroup) {
  try {
    await ElMessageBox.confirm(
      `确定删除审批规则「${row.name}」吗？已提交的历史单据使用审批快照，不受模板删除影响；但后续新提交单据将不再匹配该规则。`,
      '删除审批规则',
      { type: 'warning', confirmButtonText: '确认删除', cancelButtonText: '取消' }
    )
  } catch {
    return
  }
  try {
    await request.delete(`/admin/rules/${row.id}`)
    ElMessage.success('审批规则已删除')
    await loadData()
  } catch {
    // 错误已由拦截器提示
  }
}

onMounted(loadData)
</script>

<template>
  <div>
    <el-alert
      :title="coverage.ok ? '审批规则覆盖检查通过' : '审批规则覆盖检查提醒'"
      :description="coverage.message"
      :type="coverage.ok ? 'success' : 'warning'"
      :closable="false"
      show-icon
      style="margin-bottom: 16px"
    />

    <el-card shadow="never">
      <div class="table-head">
        <div>
          <div class="table-title">审批规则模板（共 {{ rules.length }} 条）</div>
          <div class="table-sub">模板仅影响新提交单据；历史单据使用已生成的审批节点快照，改模板不影响在途审批</div>
        </div>
        <el-button type="primary" @click="openCreate">新建审批规则</el-button>
      </div>

      <!-- 手机/窄屏：卡片列表 -->
      <div v-if="isMobile" v-loading="loading" class="mobile-card-list">
        <el-empty v-if="!loading && rules.length === 0" :image-size="70" description="暂无审批规则，请点击右上角新建" />
        <article v-for="rule in rules" :key="rule.id" class="mobile-card">
          <div class="mobile-card-head">
            <div class="mobile-card-title">{{ rule.name }}</div>
            <el-tag :type="rule.isEnabled ? 'success' : 'info'" size="small">{{ rule.isEnabled ? '启用' : '停用' }}</el-tag>
          </div>

          <div class="mobile-card-rows">
            <div class="mobile-card-row">
              <span>优先级</span>
              <span>{{ rule.priority }}（数值越小越优先）</span>
            </div>
            <div class="mobile-card-row">
              <span>金额区间（元）</span>
              <span class="range-text">{{ formatInterval(rule) }}</span>
            </div>
          </div>

          <div class="mobile-card-block">
            <span class="mobile-card-block-label">审批链</span>
            <div class="step-tags">
              <template v-for="(step, idx) in rule.steps" :key="step.stepNo">
                <el-tag
                  size="small"
                  :type="step.approverRole === 'Leader' ? 'danger' : step.approverRole === 'Finance' ? 'warning' : 'primary'"
                  effect="plain"
                >
                  {{ step.stepNo }}. {{ step.approverRoleLabel || roleLabel(step.approverRole) }}
                </el-tag>
                <span v-if="Number(idx) < rule.steps.length - 1" class="step-arrow">→</span>
              </template>
            </div>
          </div>

          <div class="mobile-card-actions">
            <el-button type="primary" plain size="small" @click="openEdit(rule)">编辑</el-button>
            <el-button type="danger" plain size="small" @click="handleDelete(rule)">删除</el-button>
          </div>
        </article>
      </div>

      <!-- 桌面端：表格视图 -->
      <el-table v-else :data="rules" v-loading="loading" border stripe>
        <el-table-column prop="priority" label="优先级" width="80" align="center" />
        <el-table-column prop="name" label="规则组名称" min-width="180" show-overflow-tooltip />

        <el-table-column label="金额区间（元，左闭右开）" width="230">
          <template #default="{ row }">
            <span class="range-text">{{ formatInterval(row) }}</span>
          </template>
        </el-table-column>

        <el-table-column label="审批链" min-width="260">
          <template #default="{ row }">
            <div class="step-tags">
              <template v-for="(step, idx) in row.steps" :key="step.stepNo">
                <el-tag size="small" :type="step.approverRole === 'Leader' ? 'danger' : step.approverRole === 'Finance' ? 'warning' : 'primary'" effect="plain">
                  {{ step.stepNo }}. {{ step.approverRoleLabel || roleLabel(step.approverRole) }}
                </el-tag>
                <span v-if="Number(idx) < row.steps.length - 1" class="step-arrow">→</span>
              </template>
            </div>
          </template>
        </el-table-column>

        <el-table-column label="状态" width="90" align="center">
          <template #default="{ row }">
            <el-tag :type="row.isEnabled ? 'success' : 'info'" size="small">{{ row.isEnabled ? '启用' : '停用' }}</el-tag>
          </template>
        </el-table-column>

        <el-table-column label="操作" width="150" align="center" fixed="right">
          <template #default="{ row }">
            <el-button type="primary" link @click="openEdit(row)">编辑</el-button>
            <el-button type="danger" link @click="handleDelete(row)">删除</el-button>
          </template>
        </el-table-column>

        <template #empty>
          <el-empty description="暂无审批规则，请点击右上角新建" />
        </template>
      </el-table>
    </el-card>

    <el-dialog
      v-model="dialogVisible"
      :title="editingId === null ? '新建审批规则' : '编辑审批规则'"
      width="620px"
      :close-on-click-modal="false"
    >
      <el-form :label-position="isMobile ? 'top' : 'right'" :label-width="isMobile ? 'auto' : '110px'">
        <el-form-item label="规则组名称" required>
          <el-input v-model="form.name" maxlength="100" show-word-limit placeholder="例如：常规报销（1000元以下）" />
        </el-form-item>

        <el-form-item label="最低金额（元）" required>
          <el-input-number
            v-model="form.minAmount"
            :min="0"
            :max="9999999999.99"
            :precision="2"
            :step="100"
            controls-position="right"
            style="width: 100%"
          />
        </el-form-item>

        <el-form-item label="最高金额（元）">
          <div class="max-amount-row">
            <el-checkbox v-model="form.unlimited">上不封顶</el-checkbox>
            <el-input-number
              v-if="!form.unlimited"
              v-model="form.maxAmount"
              :min="0.01"
              :max="9999999999.99"
              :precision="2"
              :step="100"
              controls-position="right"
              style="flex: 1"
            />
            <span v-else class="unlimited-hint">+∞（无最高金额限制）</span>
          </div>
          <div class="form-hint">区间为左闭右开 [最低, 最高)，例如最低 1000、最高 10000 表示 1000 ≤ 金额 &lt; 10000</div>
        </el-form-item>

        <el-form-item label="优先级" required>
          <el-input-number v-model="form.priority" :min="1" :max="999" :step="1" controls-position="right" />
          <span class="form-hint" style="margin-left: 10px">数值越小越优先；启用规则之间金额区间不能重叠</span>
        </el-form-item>

        <el-form-item label="启用状态">
          <el-switch v-model="form.isEnabled" active-text="启用" inactive-text="停用" />
        </el-form-item>

        <el-form-item label="审批步骤" required>
          <div class="steps-editor">
            <div v-for="(step, idx) in form.steps" :key="idx" class="step-row">
              <span class="step-index">第 {{ idx + 1 }} 级</span>
              <el-select v-model="step.approverRole" placeholder="选择审批角色" style="flex: 1">
                <el-option v-for="opt in roleOptions" :key="opt.value" :label="opt.label" :value="opt.value" />
              </el-select>
              <el-button link type="primary" :disabled="idx === 0" @click="moveStep(idx, -1)">上移</el-button>
              <el-button link type="primary" :disabled="idx === form.steps.length - 1" @click="moveStep(idx, 1)">下移</el-button>
              <el-button link type="danger" :disabled="form.steps.length <= 1" @click="removeStep(idx)">删除</el-button>
            </div>
            <el-button plain size="small" :disabled="form.steps.length >= 8" @click="addStep">+ 添加审批级</el-button>
            <div class="form-hint">审批角色仅允许：部门主管、财务、分管领导；系统会在提交时预检每一级是否有可用审批人</div>
          </div>
        </el-form-item>
      </el-form>

      <template #footer>
        <el-button :disabled="saving" @click="dialogVisible = false">取消</el-button>
        <el-button type="primary" :loading="saving" @click="handleSave">保存规则</el-button>
      </template>
    </el-dialog>
  </div>
</template>

<style scoped>
.table-head {
  display: flex;
  justify-content: space-between;
  align-items: flex-start;
  gap: 16px;
  margin-bottom: 14px;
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

.range-text {
  font-weight: 500;
  color: #303133;
  font-variant-numeric: tabular-nums;
}

.step-tags {
  display: flex;
  align-items: center;
  flex-wrap: wrap;
  gap: 4px;
}

.step-arrow {
  color: #c0c4cc;
  font-size: 12px;
}

.max-amount-row {
  display: flex;
  align-items: center;
  gap: 12px;
  width: 100%;
}

.unlimited-hint {
  color: #67c23a;
  font-weight: 600;
}

.form-hint {
  width: 100%;
  font-size: 12px;
  color: #909399;
  line-height: 1.5;
  margin-top: 4px;
}

.steps-editor {
  width: 100%;
}

.step-row {
  display: flex;
  align-items: center;
  gap: 8px;
  margin-bottom: 8px;
}

.step-index {
  width: 48px;
  font-size: 13px;
  color: #606266;
  flex-shrink: 0;
}

@media (max-width: 520px) {
  .table-head .el-button {
    width: 100%;
  }

  .max-amount-row {
    flex-wrap: wrap;
  }

  .step-row {
    flex-wrap: wrap;
  }

  .step-row :deep(.el-select) {
    flex: 1 1 calc(100% - 56px) !important;
  }

  .step-row .el-button {
    flex: 1;
    margin-left: 0;
  }
}
</style>
