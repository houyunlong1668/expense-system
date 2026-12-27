<script setup lang="ts">
import { computed, onMounted, onUnmounted, reactive, ref, watch } from 'vue'
import { ElMessage } from 'element-plus'
import request from '../utils/request'
import { useIsMobile } from '../utils/useIsMobile'
import {
  calcTotalAmountText,
  calcTotalTaxText,
  formatItemTax,
  formatLocalDate,
  toDateOnly
} from '../utils/format'
import type { ClaimDetail, ClaimFormPayload, DictItem, InvoiceConflict } from '../types/api'

interface ItemRow {
  invoiceNo: string
  invoiceDate: string
  categoryId: number
  amount: number
  taxRate: number
  description: string
}

interface PendingAttachment {
  uid: string
  file: File
  name: string
  sizeText: string
  typeLabel: string
  previewUrl?: string
}

const MAX_ATTACHMENTS = 20
const MAX_ATTACHMENT_BYTES = 5 * 1024 * 1024
const ALLOWED_ATTACHMENT_EXTS = ['.jpg', '.jpeg', '.png', '.pdf']

const props = withDefaults(
  defineProps<{
    mode: 'create' | 'edit'
    initialData?: ClaimDetail | null
    submitting?: boolean
  }>(),
  { initialData: null, submitting: false }
)

const emit = defineEmits<{
  submit: [payload: ClaimFormPayload, attachments?: File[]]
  cancel: []
}>()

const isMobile = useIsMobile()
const categories = ref<DictItem[]>([])
const checkingInvoice = ref(false)
const invoiceWarnings = ref<string[]>([])
const quickTitles = ['差旅费', '交通费', '办公用品', '业务招待费']
const attachmentInput = ref<HTMLInputElement | null>(null)
const pendingAttachments = ref<PendingAttachment[]>([])

const form = reactive({
  title: props.initialData?.title ?? '',
  categoryId: (props.initialData?.categoryId ?? undefined) as number | undefined,
  remark: props.initialData?.remark ?? ''
})

function createEmptyRow(): ItemRow {
  return {
    invoiceNo: '',
    invoiceDate: formatLocalDate(),
    categoryId: 0,
    amount: 0,
    taxRate: 0.13,
    description: ''
  }
}

const items = ref<ItemRow[]>(
  props.initialData?.items.length
    ? props.initialData.items.map((i) => ({
        invoiceNo: i.invoiceNo,
        invoiceDate: toDateOnly(i.invoiceDate),
        categoryId: i.categoryId,
        amount: i.amount,
        taxRate: i.taxRate,
        description: i.description
      }))
    : [createEmptyRow()]
)

const totalAmount = computed(() => calcTotalAmountText(items.value))
const totalTax = computed(() => calcTotalTaxText(items.value))

// 明细有任何改动后清除旧的预检结果，避免过期提示误导
watch(
  items,
  () => {
    if (invoiceWarnings.value.length) invoiceWarnings.value = []
  },
  { deep: true }
)

function addRow() {
  if (items.value.length >= 50) {
    ElMessage.warning('单张报销单最多添加 50 行明细')
    return
  }
  // 新增发票自动沿用上一张发票或主费用科目的科目与默认税率，减少重复选择
  const last = items.value[items.value.length - 1]
  const inheritedId = last?.categoryId || form.categoryId
  const cat = categories.value.find((c) => c.id === inheritedId) || categories.value[0]
  items.value.push({
    invoiceNo: '',
    invoiceDate: formatLocalDate(),
    categoryId: cat?.id ?? 0,
    amount: 0,
    taxRate: cat?.defaultTaxRate ?? 0.13,
    description: ''
  })
}

function removeRow(index: number) {
  if (items.value.length <= 1) {
    ElMessage.warning('报销单至少需要保留一条发票明细')
    return
  }
  items.value.splice(index, 1)
}

function onRowCategoryChange(row: ItemRow, index?: number) {
  const cat = categories.value.find((c) => c.id === row.categoryId)
  if (cat) row.taxRate = cat.defaultTaxRate
  // 主费用科目自动取第一张发票的科目（手机端不再单独要求选择主科目）
  if (index === 0) form.categoryId = row.categoryId
}

function onMainCategoryChange(categoryId: number) {
  // 若主科目切换，把尚未手动改过科目的空行同步为主科目（体验小便利）
  const cat = categories.value.find((c) => c.id === categoryId)
  if (!cat) return
  for (const row of items.value) {
    if (!row.invoiceNo.trim() && !row.description.trim()) {
      row.categoryId = categoryId
      row.taxRate = cat.defaultTaxRate
    }
  }
}

function applyQuickTitle(label: string) {
  form.title = `${new Date().getMonth() + 1}月${label}报销`
}

// 税率以百分数展示（最多两位小数），提交时换算为 0–1 的小数
function taxRateToPercent(rate: number) {
  return Number(((rate || 0) * 100).toFixed(2))
}

function setRowTaxPercent(row: ItemRow, value: number | null | undefined) {
  const percent = typeof value === 'number' && Number.isFinite(value) ? value : 0
  const clamped = Math.min(100, Math.max(0, percent))
  row.taxRate = Number((clamped / 100).toFixed(4))
}

// ---------- 新建时直接选择发票附件（保存草稿时一并上传） ----------
function formatFileSize(bytes: number) {
  if (bytes >= 1024 * 1024) return `${(bytes / 1024 / 1024).toFixed(1)} MB`
  return `${Math.max(1, Math.round(bytes / 1024))} KB`
}

function addPendingFiles(files: File[]) {
  if (!files.length) return
  const remaining = MAX_ATTACHMENTS - pendingAttachments.value.length
  if (remaining <= 0) {
    ElMessage.warning(`单张报销单最多添加 ${MAX_ATTACHMENTS} 个发票附件`)
    return
  }
  if (files.length > remaining) {
    ElMessage.warning(`最多还能添加 ${remaining} 个附件，超出部分已忽略`)
  }

  for (const file of files.slice(0, remaining)) {
    const dotIndex = file.name.lastIndexOf('.')
    const ext = dotIndex >= 0 ? file.name.slice(dotIndex).toLowerCase() : ''
    if (!ALLOWED_ATTACHMENT_EXTS.includes(ext)) {
      ElMessage.warning(`「${file.name}」格式不支持，仅支持 JPG / PNG / PDF`)
      continue
    }
    if (file.size <= 0) {
      ElMessage.warning(`「${file.name}」是空文件，无法添加`)
      continue
    }
    if (file.size > MAX_ATTACHMENT_BYTES) {
      ElMessage.warning(`「${file.name}」超过 5MB，无法添加`)
      continue
    }
    pendingAttachments.value.push({
      uid: `${Date.now()}-${Math.random().toString(36).slice(2, 8)}`,
      file,
      name: file.name,
      sizeText: formatFileSize(file.size),
      typeLabel: ext === '.pdf' ? 'PDF 文档' : '发票图片',
      previewUrl: ext === '.pdf' ? undefined : URL.createObjectURL(file)
    })
  }
}

function triggerAttachmentPick() {
  attachmentInput.value?.click()
}

function onAttachmentSelect(event: Event) {
  const input = event.target as HTMLInputElement
  addPendingFiles(Array.from(input.files || []))
  input.value = ''
}

function onAttachmentDrop(event: DragEvent) {
  addPendingFiles(Array.from(event.dataTransfer?.files || []))
}

function removePendingAttachment(index: number) {
  const [removed] = pendingAttachments.value.splice(index, 1)
  if (removed?.previewUrl) URL.revokeObjectURL(removed.previewUrl)
}

onUnmounted(() => {
  for (const att of pendingAttachments.value) {
    if (att.previewUrl) URL.revokeObjectURL(att.previewUrl)
  }
})

onMounted(async () => {
  try {
    const res = await request.get('/dictionaries/categories')
    categories.value = (res.data as { data: DictItem[] }).data
    if (props.mode === 'create' && categories.value.length) {
      form.categoryId = categories.value[0].id
      items.value[0].categoryId = categories.value[0].id
      items.value[0].taxRate = categories.value[0].defaultTaxRate
    }
  } catch {
    // 错误已由拦截器提示
  }
})

async function checkInvoices() {
  const invoiceNos = items.value.map((i) => i.invoiceNo.trim()).filter(Boolean)
  if (!invoiceNos.length) {
    ElMessage.warning('请先填写发票号码再执行预检')
    return
  }
  checkingInvoice.value = true
  try {
    const res = await request.post('/claims/invoice-check', { invoiceNos })
    const conflicts = (res.data as { data: InvoiceConflict[] }).data
    if (conflicts.length === 0) {
      invoiceWarnings.value = []
      ElMessage.success('未发现与其他有效报销单冲突的发票号（最终以提交审批时的查重为准）')
    } else {
      invoiceWarnings.value = conflicts.map(
        (c) =>
          `发票号 ${c.invoiceNo} 已在其他 ${c.activeClaimCount} 张「审批中 / 待打款 / 已完成」单据中使用，提交审批时将被拦截`
      )
      ElMessage.warning(`发现 ${conflicts.length} 个发票号码与其他有效单据重复`)
    }
  } catch {
    // 错误已由拦截器提示
  } finally {
    checkingInvoice.value = false
  }
}

function submit() {
  if (!form.title.trim()) {
    ElMessage.warning('请填写报销事由标题')
    return
  }
  if (isMobile.value && items.value[0]) {
    form.categoryId = items.value[0].categoryId || form.categoryId
  }
  if (!form.categoryId) {
    ElMessage.warning('请选择费用科目')
    return
  }
  if (!items.value.length) {
    ElMessage.warning('报销明细至少需要一条发票记录')
    return
  }
  for (let i = 0; i < items.value.length; i++) {
    const r = items.value[i]
    if (!r.invoiceNo.trim() || !r.categoryId || !r.amount || r.amount <= 0 || !r.invoiceDate) {
      ElMessage.warning(`第 ${i + 1} 张发票的发票号、开票日期、费用科目和含税金额（>0）均为必填`)
      return
    }
    if (!Number.isFinite(r.taxRate) || r.taxRate < 0 || r.taxRate > 1) {
      ElMessage.warning(`第 ${i + 1} 张发票的税率须在 0%–100% 之间`)
      return
    }
  }

  emit(
    'submit',
    {
      title: form.title.trim(),
      categoryId: form.categoryId,
      remark: form.remark.trim(),
      items: items.value.map((r) => ({
        invoiceNo: r.invoiceNo.trim(),
        invoiceDate: r.invoiceDate,
        categoryId: r.categoryId,
        amount: Number(r.amount),
        taxRate: r.taxRate,
        description: r.description?.trim() || ''
      }))
    },
    props.mode === 'create' ? pendingAttachments.value.map((att) => att.file) : []
  )
}
</script>

<template>
  <div>
    <el-alert
      v-if="mode === 'edit' && initialData && initialData.status !== 'Draft'"
      :title="`当前单据状态为「${initialData.statusLabel}」，修改保存后仍保持该状态，需重新提交审批后才会再次占用预算与发票号。`"
      type="info"
      :closable="false"
      show-icon
      style="margin-bottom: 16px"
    />

    <el-card class="form-card">
      <template #header><span class="card-title">报销单基本信息</span></template>
      <el-form
        :model="form"
        :label-position="isMobile ? 'top' : 'right'"
        :label-width="isMobile ? 'auto' : '100px'"
      >
        <el-row :gutter="20">
          <el-col :xs="24" :sm="isMobile ? 24 : 10">
            <el-form-item label="报销事由" required>
              <el-input
                v-model="form.title"
                :size="isMobile ? 'large' : 'default'"
                placeholder="如：12月杭州出差差旅费报销"
                maxlength="100"
              />
              <div v-if="isMobile && !form.title" class="quick-titles" aria-label="报销事由快捷模板">
                <button
                  v-for="label in quickTitles"
                  :key="label"
                  type="button"
                  class="quick-title-chip"
                  @click="applyQuickTitle(label)"
                >
                  {{ label }}
                </button>
              </div>
            </el-form-item>
          </el-col>
          <el-col v-if="!isMobile" :xs="24" :sm="8">
            <el-form-item label="主费用科目" required>
              <el-select
                v-model="form.categoryId"
                placeholder="请选择"
                style="width: 100%"
                @change="onMainCategoryChange"
              >
                <el-option v-for="c in categories" :key="c.id" :label="c.name" :value="c.id" />
              </el-select>
            </el-form-item>
          </el-col>
        </el-row>

        <el-form-item label="备注说明">
          <el-input v-model="form.remark" type="textarea" :rows="2" placeholder="补充说明（选填）" maxlength="500" />
        </el-form-item>
      </el-form>
    </el-card>

    <el-card class="form-card">
      <template #header>
        <div class="items-header">
          <span class="items-header-title">
            发票与费用明细<span class="items-count">（共 {{ items.length }}/50 行，金额自动汇总）</span>
          </span>
          <div class="items-header-actions">
            <el-button size="small" :loading="checkingInvoice" @click="checkInvoices">发票占用预检</el-button>
            <el-button type="primary" plain size="small" @click="addRow">+ 添加明细行</el-button>
          </div>
        </div>
      </template>

      <el-alert
        v-for="(msg, idx) in invoiceWarnings"
        :key="idx"
        :title="msg"
        type="warning"
        :closable="false"
        show-icon
        style="margin-bottom: 8px"
      />

      <!-- 手机端：每张发票一张卡片，全部字段直接展开，避免隐藏关键信息 -->
      <div v-if="isMobile" class="invoice-cards">
        <div v-for="(row, index) in items" :key="index" class="invoice-card">
          <div class="invoice-card-head">
            <span class="invoice-card-title">发票 {{ index + 1 }}</span>
            <el-button v-if="items.length > 1" link type="danger" size="small" @click="removeRow(index)">
              删除
            </el-button>
          </div>

          <div class="m-field">
            <label class="m-label">发票号码 <span class="m-req">*</span></label>
            <el-input v-model="row.invoiceNo" placeholder="请输入发票号码" maxlength="50" size="large" />
          </div>

          <div class="m-grid">
            <div class="m-field">
              <label class="m-label">含税金额（元）<span class="m-req">*</span></label>
              <el-input-number
                v-model="row.amount"
                :min="0.01"
                :precision="2"
                controls-position="right"
                size="large"
                class="m-full"
              />
            </div>
            <div class="m-field">
              <label class="m-label">开票日期 <span class="m-req">*</span></label>
              <el-date-picker
                v-model="row.invoiceDate"
                type="date"
                value-format="YYYY-MM-DD"
                placeholder="选择日期"
                size="large"
                class="m-full"
              />
            </div>
          </div>

          <div class="m-field">
            <label class="m-label">费用科目 <span class="m-req">*</span></label>
            <el-select
              v-model="row.categoryId"
              placeholder="请选择费用科目"
              size="large"
              class="m-full"
              @change="onRowCategoryChange(row, index)"
            >
              <el-option v-for="c in categories" :key="c.id" :label="c.name" :value="c.id" />
            </el-select>
          </div>

          <div class="m-field">
            <label class="m-label m-label-row">
              <span>税率（%）</span>
              <span class="m-tax-inline">税额自动计算：¥ {{ formatItemTax(row.amount, row.taxRate) }}</span>
            </label>
            <el-input-number
              :model-value="taxRateToPercent(row.taxRate)"
              :min="0"
              :max="100"
              :precision="2"
              :controls="false"
              size="large"
              placeholder="如 6"
              class="m-full tax-rate-input"
              @update:model-value="setRowTaxPercent(row, $event)"
            >
              <template #suffix>
                <span class="tax-rate-suffix" aria-hidden="true">%</span>
              </template>
            </el-input-number>
          </div>

          <div class="m-field">
            <label class="m-label">费用说明（选填）</label>
            <el-input v-model="row.description" placeholder="如：杭州出差高铁票" maxlength="200" size="large" />
          </div>
        </div>

        <button type="button" class="add-invoice-btn" @click="addRow">
          <el-icon><Plus /></el-icon>
          添加一张发票
        </button>
      </div>

      <!-- 桌面端：保留明细表格 -->
      <el-table v-else :data="items" border style="margin-top: 8px">
        <el-table-column type="index" label="#" width="50" align="center" />
        <el-table-column label="发票号码" min-width="170">
          <template #default="{ row }">
            <el-input v-model="row.invoiceNo" placeholder="发票号码" maxlength="50" />
          </template>
        </el-table-column>
        <el-table-column label="开票日期" width="155">
          <template #default="{ row }">
            <el-date-picker v-model="row.invoiceDate" type="date" value-format="YYYY-MM-DD" style="width: 100%" />
          </template>
        </el-table-column>
        <el-table-column label="费用科目" width="130">
          <template #default="{ row, $index }">
            <el-select v-model="row.categoryId" @change="onRowCategoryChange(row, $index)">
              <el-option v-for="c in categories" :key="c.id" :label="c.name" :value="c.id" />
            </el-select>
          </template>
        </el-table-column>
        <el-table-column label="含税金额（元）" width="150">
          <template #default="{ row }">
            <el-input-number v-model="row.amount" :min="0.01" :precision="2" style="width: 100%" controls-position="right" />
          </template>
        </el-table-column>
        <el-table-column label="税率（%）" width="120">
          <template #default="{ row }">
            <el-input-number
              :model-value="taxRateToPercent(row.taxRate)"
              :min="0"
              :max="100"
              :precision="2"
              :controls="false"
              size="small"
              placeholder="如 6"
              class="tax-rate-input"
              @update:model-value="setRowTaxPercent(row, $event)"
            >
              <template #suffix>
                <span class="tax-rate-suffix" aria-hidden="true">%</span>
              </template>
            </el-input-number>
          </template>
        </el-table-column>
        <el-table-column label="税额（元）" width="100" align="right">
          <template #default="{ row }">{{ formatItemTax(row.amount, row.taxRate) }}</template>
        </el-table-column>
        <el-table-column label="事由说明" min-width="150">
          <template #default="{ row }">
            <el-input v-model="row.description" placeholder="费用说明" maxlength="200" />
          </template>
        </el-table-column>
        <el-table-column label="操作" width="70" align="center" fixed="right">
          <template #default="{ $index }">
            <el-button link type="danger" @click="removeRow($index)">删除</el-button>
          </template>
        </el-table-column>
      </el-table>

    </el-card>

    <!-- 新建时直接添加发票附件；保存草稿时自动创建单据并上传 -->
    <el-card v-if="mode === 'create'" class="form-card attachment-card">
      <template #header>
        <div class="attachments-header">
          <span class="items-header-title">
            发票附件<span class="items-count">（已选 {{ pendingAttachments.length }}/{{ MAX_ATTACHMENTS }}，保存草稿时一并上传）</span>
          </span>
        </div>
      </template>

      <input
        ref="attachmentInput"
        type="file"
        class="attachment-input"
        accept=".jpg,.jpeg,.png,.pdf"
        multiple
        @change="onAttachmentSelect"
      />

      <div
        class="attachment-picker"
        :class="{ 'is-empty': pendingAttachments.length === 0 }"
        @dragover.prevent
        @drop.prevent="onAttachmentDrop"
      >
        <div class="attachment-picker-text">
          <div class="attachment-picker-title">添加发票照片或 PDF</div>
          <div class="attachment-picker-hint">支持 JPG / PNG / PDF，单个不超过 5MB，最多 {{ MAX_ATTACHMENTS }} 个</div>
        </div>
        <button type="button" class="attachment-pick-btn" @click="triggerAttachmentPick">
          <el-icon><Plus /></el-icon>
          选择文件
        </button>
      </div>

      <div v-if="pendingAttachments.length" class="attachment-list">
        <div v-for="(att, index) in pendingAttachments" :key="att.uid" class="attachment-item">
          <div class="attachment-thumb">
            <img v-if="att.previewUrl" :src="att.previewUrl" :alt="att.name" />
            <el-icon v-else :size="22"><Document /></el-icon>
          </div>
          <div class="attachment-info">
            <div class="attachment-name" :title="att.name">{{ att.name }}</div>
            <div class="attachment-meta">{{ att.typeLabel }} · {{ att.sizeText }}</div>
          </div>
          <button type="button" class="attachment-remove" @click="removePendingAttachment(index)">移除</button>
        </div>
      </div>
    </el-card>

    <div class="form-footer">
      <div class="form-totals">
        <span class="total-tax">税额合计<b>¥ {{ totalTax }}</b></span>
        <span class="total-amount">报销总额<b>¥ {{ totalAmount }}</b></span>
      </div>
      <div class="form-actions">
        <el-button :size="isMobile ? 'large' : 'default'" @click="emit('cancel')">返回</el-button>
        <el-button
          type="primary"
          :size="isMobile ? 'large' : 'default'"
          :loading="submitting"
          @click="submit"
        >
          {{ mode === 'create' ? (pendingAttachments.length ? '保存并上传附件' : '保存草稿') : '保存修改' }}
        </el-button>
      </div>
    </div>
  </div>
</template>

<style scoped>
.form-card {
  margin-bottom: 16px;
}

.card-title {
  font-weight: 600;
}

.items-header {
  display: flex;
  align-items: center;
  justify-content: space-between;
  gap: 10px;
  flex-wrap: wrap;
}

.items-header-title {
  font-size: 15px;
  font-weight: 600;
  color: #0f172a;
}

.items-count {
  font-size: 12px;
  font-weight: 400;
  color: #909399;
}

.items-header-actions {
  display: flex;
  align-items: center;
  gap: 8px;
  flex-wrap: wrap;
}

.items-header-actions :deep(.el-button + .el-button) {
  margin-left: 0;
}

/* ---------- 手机端快捷填写与发票卡片 ---------- */
.quick-titles {
  flex: 0 0 100%;
  display: flex;
  align-items: center;
  flex-wrap: wrap;
  gap: 8px;
  margin-top: 8px;
}

.quick-title-chip {
  padding: 6px 12px;
  border: 1px solid #dbeafe;
  border-radius: 999px;
  background: #eff6ff;
  color: #1d4ed8;
  font-family: inherit;
  font-size: 12px;
  line-height: 1.5;
  white-space: nowrap;
  cursor: pointer;
}

.quick-title-chip:active {
  background: #dbeafe;
}

.invoice-cards {
  display: flex;
  flex-direction: column;
  gap: 12px;
  margin-top: 8px;
}

.invoice-card {
  display: flex;
  flex-direction: column;
  gap: 10px;
  padding: 14px;
  border: 1px solid #e2e8f0;
  border-radius: 10px;
  background: #ffffff;
}

.invoice-card-head {
  display: flex;
  align-items: center;
  justify-content: space-between;
  gap: 8px;
}

.invoice-card-title {
  padding: 3px 10px;
  border-radius: 6px;
  background: #eff6ff;
  color: #1d4ed8;
  font-size: 13px;
  font-weight: 600;
}

.m-field {
  display: flex;
  flex-direction: column;
  gap: 5px;
  min-width: 0;
}

.m-label {
  font-size: 12px;
  line-height: 1.4;
  color: #64748b;
}

.m-req {
  color: #ef4444;
}

.m-grid {
  display: grid;
  grid-template-columns: 1fr;
  gap: 10px;
}

.m-full {
  width: 100% !important;
}

.m-label-row {
  display: flex;
  align-items: baseline;
  justify-content: space-between;
  flex-wrap: wrap;
  gap: 2px 8px;
}

.m-tax-inline {
  color: #b45309;
  font-size: 11.5px;
  font-weight: 500;
  white-space: nowrap;
}

.tax-rate-input {
  width: 100%;
}

.tax-rate-suffix {
  color: #64748b;
  font-size: 13px;
  font-weight: 500;
  line-height: 1;
  pointer-events: none;
}

.add-invoice-btn {
  display: flex;
  align-items: center;
  justify-content: center;
  gap: 6px;
  width: 100%;
  height: 42px;
  border: 1px dashed #93c5fd;
  border-radius: 8px;
  background: #f8fbff;
  color: #1d4ed8;
  font-family: inherit;
  font-size: 14px;
  font-weight: 500;
  cursor: pointer;
}

.add-invoice-btn:active {
  background: #eff6ff;
}

.quick-title-chip:focus-visible,
.add-invoice-btn:focus-visible {
  outline: 2px solid #93c5fd;
  outline-offset: 2px;
}

/* ---------- 新建时直接选择发票附件 ---------- */
.attachments-header {
  display: flex;
  align-items: center;
  justify-content: space-between;
  gap: 10px;
  flex-wrap: wrap;
}

.attachment-input {
  display: none;
}

.attachment-picker {
  display: flex;
  align-items: center;
  justify-content: space-between;
  gap: 12px;
  flex-wrap: wrap;
  padding: 14px 16px;
  border: 1px dashed #cbd5e1;
  border-radius: 8px;
  background: #f8fafc;
}

.attachment-picker.is-empty {
  border-color: #93c5fd;
  background: #f8fbff;
}

.attachment-picker-text {
  min-width: 0;
}

.attachment-picker-title {
  color: #0f172a;
  font-size: 14px;
  font-weight: 600;
  line-height: 1.5;
}

.attachment-picker-hint {
  margin-top: 2px;
  color: #64748b;
  font-size: 12px;
  line-height: 1.5;
}

.attachment-pick-btn {
  display: inline-flex;
  align-items: center;
  justify-content: center;
  gap: 5px;
  height: 36px;
  padding: 0 14px;
  border: 1px solid #1d4ed8;
  border-radius: 6px;
  background: #1d4ed8;
  color: #ffffff;
  font-family: inherit;
  font-size: 13px;
  font-weight: 500;
  cursor: pointer;
  flex-shrink: 0;
  transition: background-color 0.16s ease;
}

.attachment-pick-btn:hover {
  background: #1e40af;
}

.attachment-pick-btn:focus-visible,
.attachment-remove:focus-visible {
  outline: 2px solid #93c5fd;
  outline-offset: 2px;
}

.attachment-list {
  display: flex;
  flex-direction: column;
  gap: 8px;
  margin-top: 12px;
}

.attachment-item {
  display: flex;
  align-items: center;
  gap: 10px;
  padding: 9px 10px;
  border: 1px solid #e5e7eb;
  border-radius: 8px;
  background: #ffffff;
}

.attachment-thumb {
  display: flex;
  align-items: center;
  justify-content: center;
  width: 42px;
  height: 42px;
  border-radius: 6px;
  background: #f1f5f9;
  color: #64748b;
  overflow: hidden;
  flex-shrink: 0;
}

.attachment-thumb img {
  display: block;
  width: 100%;
  height: 100%;
  object-fit: cover;
}

.attachment-info {
  flex: 1;
  min-width: 0;
}

.attachment-name {
  overflow: hidden;
  text-overflow: ellipsis;
  white-space: nowrap;
  color: #0f172a;
  font-size: 13px;
  font-weight: 500;
  line-height: 1.5;
}

.attachment-meta {
  margin-top: 1px;
  color: #64748b;
  font-size: 11.5px;
  line-height: 1.45;
}

.attachment-remove {
  display: inline-flex;
  align-items: center;
  justify-content: center;
  flex-shrink: 0;
  min-height: 36px;
  padding: 8px 6px;
  border: none;
  background: transparent;
  color: #dc2626;
  font-family: inherit;
  font-size: 12.5px;
  cursor: pointer;
}

.attachment-remove:hover {
  color: #b91c1c;
}

/* ---------- 金额汇总与操作区 ---------- */
.form-footer {
  display: flex;
  align-items: center;
  justify-content: space-between;
  gap: 12px;
  flex-wrap: wrap;
  margin-bottom: 16px;
  padding: 14px 18px;
  border: 1px solid #e4e7ed;
  border-radius: 4px;
  background: #ffffff;
}

.form-totals {
  display: flex;
  align-items: baseline;
  flex-wrap: wrap;
  gap: 8px 16px;
  color: #606266;
  font-size: 13px;
}

.total-tax b {
  margin-left: 6px;
  color: #b45309;
  font-size: 15px;
  font-weight: 600;
}

.total-amount {
  color: #334155;
  font-size: 14px;
  font-weight: 500;
}

.total-amount b {
  margin-left: 8px;
  color: #dc2626;
  font-size: 20px;
  font-weight: 700;
}

.form-actions {
  display: flex;
  align-items: center;
  gap: 10px;
}

.form-actions :deep(.el-button + .el-button) {
  margin-left: 0;
}

@media (max-width: 768px) {
  .form-card :deep(.el-card__header) {
    padding: 12px 14px;
  }

  .form-card :deep(.el-card__body) {
    padding: 14px;
  }

  .items-header {
    align-items: flex-start;
    gap: 10px;
  }

  .items-header-title {
    font-size: 14px;
    line-height: 1.5;
  }

  .items-header-actions {
    width: 100%;
  }

  .items-header-actions .el-button {
    flex: 1;
    height: 36px;
    margin-left: 0;
  }

  .attachment-picker {
    padding: 12px;
  }

  .attachment-pick-btn {
    width: 100%;
    height: 38px;
  }

  .form-footer {
    flex-direction: column;
    align-items: stretch;
    gap: 12px;
    margin-bottom: 8px;
    padding: 14px;
  }

  .form-totals {
    justify-content: space-between;
    width: 100%;
    gap: 8px;
  }

  .form-actions {
    width: 100%;
  }

  .form-actions .el-button {
    flex: 1;
    margin-left: 0;
  }
}

@media (prefers-reduced-motion: reduce) {
  .attachment-pick-btn {
    transition: none;
  }
}
</style>
