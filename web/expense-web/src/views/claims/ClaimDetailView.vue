<script setup lang="ts">
import { computed, onMounted, ref } from 'vue'
import { useRoute, useRouter } from 'vue-router'
import { ElMessage, ElMessageBox } from 'element-plus'
import type { UploadRequestOptions } from 'element-plus'
import request from '../../utils/request'
import { formatDateTime, formatTaxRate, toDateOnly } from '../../utils/format'
import { useIsMobile } from '../../utils/useIsMobile'
import { useUserStore } from '../../stores/user'
import ActionConfirmDialog from '../../components/ActionConfirmDialog.vue'
import type { ApprovalRecordInfo, AttachmentInfo, ClaimDetail } from '../../types/api'

type ActionKind = 'review-approve' | 'review-reject' | 'pay-confirm' | 'pay-reject'
type ActionVariant = 'approve' | 'pay' | 'reject'

interface ActionDialogConfig {
  variant: ActionVariant
  title: string
  description: string
  confirmText: string
  keyword?: string
  keywordLabel?: string
  reasonRequired?: boolean
  reasonLabel?: string
  reasonPlaceholder?: string
  noteLabel?: string
  note?: string
  summary: Array<{ label: string; value: string; highlight?: boolean }>
  hint: string
}

const route = useRoute()
const router = useRouter()
const userStore = useUserStore()
const isMobile = useIsMobile()
const claimId = Number(route.params.id)

const detail = ref<ClaimDetail | null>(null)
const loading = ref(true)
const loadError = ref('')
const operating = ref(false)
const reviewComment = ref('')
const uploading = ref(false)
const actionVisible = ref(false)
const actionKind = ref<ActionKind | null>(null)
const actionReason = ref('')

const isOwner = computed(() => !!detail.value && userStore.userInfo?.id === detail.value.userId)
const isEditableStatus = computed(
  () => !!detail.value && ['Draft', 'Rejected', 'Withdrawn'].includes(detail.value.status)
)
const canSubmit = computed(() => isOwner.value && isEditableStatus.value)
const submitLabel = computed(() => (detail.value?.status === 'Draft' ? '提交审批' : '重新提交审批'))
const canWithdraw = computed(() => isOwner.value && detail.value?.status === 'PendingApproval')
const canEdit = computed(() => isOwner.value && isEditableStatus.value)
const canManageAttachments = computed(() => isOwner.value && isEditableStatus.value)
const canDelete = computed(() => isOwner.value && detail.value?.status === 'Draft')
const canVoid = computed(
  () => isOwner.value && !!detail.value && ['Rejected', 'Withdrawn'].includes(detail.value.status)
)

const canReview = computed(() => {
  const d = detail.value
  const u = userStore.userInfo
  if (!d || !u || d.status !== 'PendingApproval') return false
  if (!['DeptManager', 'Finance', 'Leader'].includes(u.role)) return false
  if (u.role !== d.currentApproverRole) return false
  if (u.role === 'DeptManager' && u.departmentId !== d.departmentId) return false
  if (u.id === d.userId) return false
  return true
})

const canPay = computed(
  () => userStore.userInfo?.role === 'Finance' && detail.value?.status === 'PendingPayment'
)

const isPaymentRejected = computed(() => {
  const d = detail.value
  if (!d || d.status !== 'Rejected') return false
  return d.approvalRecords.some(
    (r) => r.round === d.currentRound && r.approverRole === 'Finance' && r.action === 'Rejected' && r.stepNo > d.approvalSteps.length
  )
})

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

// ---------- 审批流程时间线 ----------
type FlowNodeState = 'done' | 'active' | 'wait' | 'error' | 'skipped'
type FlowTone = 'active' | 'done' | 'error' | 'muted'

interface FlowNode {
  key: string
  title: string
  roleLabel: string
  resultText: string
  state: FlowNodeState
  time?: string
  fullTime?: string
  actorText?: string
  comment?: string
  commentLabel?: string
}

interface FlowRoundGroup {
  round: number
  isCurrent: boolean
  nodes: FlowNode[]
}

const flowSummary = computed<{ text: string; tone: FlowTone }>(() => {
  const d = detail.value
  if (!d) return { text: '', tone: 'muted' }
  switch (d.status) {
    case 'Draft':
      return { text: '草稿未提交', tone: 'muted' }
    case 'PendingApproval':
      return {
        text: d.currentApproverRoleLabel ? `当前：待${d.currentApproverRoleLabel}审批` : '审批处理中',
        tone: 'active'
      }
    case 'PendingPayment':
      return { text: '当前：待财务打款', tone: 'active' }
    case 'Completed':
      return { text: '已完成归档', tone: 'done' }
    case 'Rejected':
      return { text: isPaymentRejected.value ? '财务退回修改' : '审批已驳回', tone: 'error' }
    case 'AuditRejected':
      return { text: '事后稽核造假驳回', tone: 'error' }
    case 'Withdrawn':
      return { text: '申请人已撤回', tone: 'muted' }
    case 'Cancelled':
      return { text: '单据已作废', tone: 'muted' }
    default:
      return { text: d.statusLabel, tone: 'muted' }
  }
})

function shortFlowTime(value?: string | null) {
  if (!value) return ''
  const date = new Date(value)
  if (Number.isNaN(date.getTime())) return value
  const pad = (n: number) => String(n).padStart(2, '0')
  return `${pad(date.getMonth() + 1)}-${pad(date.getDate())} ${pad(date.getHours())}:${pad(date.getMinutes())}`
}

function isPaymentRejectRecord(record: ApprovalRecordInfo) {
  return record.comment.startsWith('财务打款复核退回')
}

function isAuditRecord(record: ApprovalRecordInfo) {
  return record.comment.startsWith('事后稽核')
}

function buildApprovalRecordNode(record: ApprovalRecordInfo, prefix: string): FlowNode {
  const ok = record.action === 'Approved'
  return {
    key: `${prefix}-step-${record.round}-${record.stepNo}-${record.id}`,
    title: `第 ${record.stepNo} 级 · ${record.approverName}`,
    roleLabel: record.approverRoleLabel,
    resultText: ok ? '审批通过' : '审批驳回',
    state: ok ? 'done' : 'error',
    time: shortFlowTime(record.createdAt),
    fullTime: formatDateTime(record.createdAt),
    comment: record.comment || '无',
    commentLabel: ok ? '审批意见' : '驳回意见'
  }
}

function buildPaymentRejectNode(record: ApprovalRecordInfo, prefix: string): FlowNode {
  const reason = record.comment.replace(/^财务打款复核退回：?/, '').trim() || record.comment
  return {
    key: `${prefix}-finance-${record.round}-${record.id}`,
    title: `财务复核与打款 · ${record.approverName}`,
    roleLabel: '财务',
    resultText: '打款退回',
    state: 'error',
    time: shortFlowTime(record.createdAt),
    fullTime: formatDateTime(record.createdAt),
    comment: reason,
    commentLabel: '退回原因'
  }
}

function buildAuditNode(record: ApprovalRecordInfo, prefix: string): FlowNode {
  const passed = record.action === 'Approved'
  return {
    key: `${prefix}-audit-${record.round}-${record.id}`,
    title: `事后稽核 · ${record.approverName}`,
    roleLabel: record.approverRoleLabel || '稽核人',
    resultText: passed ? '稽核通过' : '造假驳回',
    state: passed ? 'done' : 'error',
    time: shortFlowTime(record.createdAt),
    fullTime: formatDateTime(record.createdAt),
    comment: record.comment || '无',
    commentLabel: '稽核意见'
  }
}

const currentRoundNodes = computed<FlowNode[]>(() => {
  const d = detail.value
  if (!d || d.status === 'Draft') return []

  const round = d.currentRound
  const records = d.approvalRecords.filter((r) => r.round === round)
  const nodes: FlowNode[] = []

  if (d.submittedAt || d.approvalSteps.length || records.length) {
    nodes.push({
      key: `start-${round}`,
      title: '发起申请',
      roleLabel: '申请人',
      resultText: '已提交',
      state: 'done',
      time: shortFlowTime(d.submittedAt),
      fullTime: d.submittedAt ? formatDateTime(d.submittedAt) : undefined,
      actorText: `申请人：${d.applicantName} · ${d.departmentName}`
    })
  }

  for (const step of d.approvalSteps) {
    const record = records.find(
      (r) => r.stepNo === step.stepNo && !isPaymentRejectRecord(r) && !isAuditRecord(r)
    )

    if (record) {
      nodes.push({
        ...buildApprovalRecordNode(record, 'cur'),
        key: `cur-step-${round}-${step.stepNo}`,
        roleLabel: record.approverRoleLabel || step.approverRoleLabel
      })
      continue
    }

    if (step.nodeStatus === 'Pending') {
      const active = d.status === 'PendingApproval' && d.currentStep === step.stepNo
      nodes.push({
        key: `cur-step-${round}-${step.stepNo}`,
        title: active ? `第 ${step.stepNo} 级 · 待审批` : `第 ${step.stepNo} 级`,
        roleLabel: step.approverRoleLabel,
        resultText: active ? '当前节点' : '待审批',
        state: active ? 'active' : 'wait',
        time: active ? '进行中' : '',
        comment: active ? `等待${step.approverRoleLabel}审批，处理后进度将在此更新` : undefined,
        commentLabel: active ? '当前进度' : undefined
      })
    } else if (step.nodeStatus === 'Approved') {
      nodes.push({
        key: `cur-step-${round}-${step.stepNo}`,
        title: `第 ${step.stepNo} 级`,
        roleLabel: step.approverRoleLabel,
        resultText: '审批通过',
        state: 'done',
        time: shortFlowTime(step.actedAt),
        fullTime: step.actedAt ? formatDateTime(step.actedAt) : undefined,
        comment: '无',
        commentLabel: '审批意见'
      })
    } else if (step.nodeStatus === 'Rejected') {
      nodes.push({
        key: `cur-step-${round}-${step.stepNo}`,
        title: `第 ${step.stepNo} 级`,
        roleLabel: step.approverRoleLabel,
        resultText: '审批驳回',
        state: 'error',
        time: shortFlowTime(step.actedAt),
        fullTime: step.actedAt ? formatDateTime(step.actedAt) : undefined,
        comment: '无',
        commentLabel: '驳回意见'
      })
    } else {
      nodes.push({
        key: `cur-step-${round}-${step.stepNo}`,
        title: `第 ${step.stepNo} 级`,
        roleLabel: step.approverRoleLabel,
        resultText: '未审结',
        state: 'skipped',
        time: '',
        comment: d.status === 'Withdrawn'
          ? '申请人已撤回，本节点不再进入审批'
          : d.status === 'Cancelled'
            ? '单据已作废，本节点不再进入审批'
            : '前序节点已驳回，本节点未进入审批',
        commentLabel: '说明'
      })
    }
  }

  // 财务复核与打款节点（审批链之后）
  const paymentReject = records.find(isPaymentRejectRecord)
  if (paymentReject) {
    nodes.push(buildPaymentRejectNode(paymentReject, 'cur'))
  } else if (d.status === 'PendingPayment') {
    nodes.push({
      key: `cur-finance-${round}`,
      title: '财务复核与打款',
      roleLabel: '财务',
      resultText: '当前节点',
      state: 'active',
      time: '进行中',
      comment: '等待财务复核票据并确认打款，处理后进度将在此更新',
      commentLabel: '当前进度'
    })
  } else if (d.status === 'Completed' || d.status === 'AuditRejected') {
    nodes.push({
      key: `cur-finance-${round}`,
      title: '财务复核与打款',
      roleLabel: '财务',
      resultText: '已确认打款',
      state: 'done',
      time: shortFlowTime(d.completedAt),
      fullTime: d.completedAt ? formatDateTime(d.completedAt) : undefined,
      comment: '财务复核通过并确认打款，单据已完成归档',
      commentLabel: '处理结果'
    })
  } else if (d.status === 'PendingApproval') {
    nodes.push({
      key: `cur-finance-${round}`,
      title: '财务复核与打款',
      roleLabel: '财务',
      resultText: '待打款',
      state: 'wait',
      time: ''
    })
  } else {
    nodes.push({
      key: `cur-finance-${round}`,
      title: '财务复核与打款',
      roleLabel: '财务',
      resultText: '未审结',
      state: 'skipped',
      time: '',
      comment: d.status === 'Cancelled' ? '单据已作废，未进入财务打款环节' : '审批流程已终止，未进入财务打款环节',
      commentLabel: '说明'
    })
  }

  // 事后稽核节点（沿用审批记录，仅归档后存在）
  const auditRecord = records.find(isAuditRecord)
  if (auditRecord) {
    nodes.push(buildAuditNode(auditRecord, 'cur'))
  }

  return nodes
})

function buildHistoryNodes(round: number, records: ApprovalRecordInfo[]): FlowNode[] {
  const d = detail.value
  if (!d) return []
  const nodes: FlowNode[] = [
    {
      key: `hist-${round}-start`,
      title: '发起申请',
      roleLabel: '申请人',
      resultText: '已提交',
      state: 'done',
      actorText: `申请人：${d.applicantName} · ${d.departmentName}`
    }
  ]

  const ordered = [...records].sort((a, b) => a.stepNo - b.stepNo || a.id - b.id)
  for (const record of ordered) {
    const prefix = `hist-${round}`
    if (isPaymentRejectRecord(record)) {
      nodes.push(buildPaymentRejectNode(record, prefix))
    } else if (isAuditRecord(record)) {
      nodes.push(buildAuditNode(record, prefix))
    } else {
      nodes.push(buildApprovalRecordNode(record, prefix))
    }
  }
  return nodes
}

const flowGroups = computed<FlowRoundGroup[]>(() => {
  const d = detail.value
  if (!d) return []
  const groups: FlowRoundGroup[] = [
    { round: d.currentRound, isCurrent: true, nodes: currentRoundNodes.value }
  ]

  const pastRounds = [...new Set(d.approvalRecords.map((r) => r.round))]
    .filter((round) => round < d.currentRound)
    .sort((a, b) => b - a)

  for (const round of pastRounds) {
    const records = d.approvalRecords.filter((r) => r.round === round)
    groups.push({
      round,
      isCurrent: false,
      nodes: buildHistoryNodes(round, records)
    })
  }
  return groups
})

async function loadDetail() {
  loading.value = true
  loadError.value = ''
  try {
    const res = await request.get(`/claims/${claimId}`)
    detail.value = (res.data as { data: ClaimDetail }).data
  } catch (err) {
    detail.value = null
    const msg = (err as { response?: { data?: { message?: string } } })?.response?.data?.message
    loadError.value = msg || '加载报销详情失败'
  } finally {
    loading.value = false
  }
}

async function handleSubmit() {
  if (!detail.value) return
  try {
    await ElMessageBox.confirm(
      '提交后系统将校验跨单发票重复与部门月度预算，并生成审批链快照。进入审批后明细与附件将冻结不可修改，是否确认提交？',
      '提交审批确认',
      { type: 'info', confirmButtonText: '确认提交', cancelButtonText: '取消' }
    )
  } catch {
    return
  }
  operating.value = true
  try {
    await request.post(`/claims/${claimId}/submit`)
    ElMessage.success('提交审批成功，已通知第 1 级审批人')
    await loadDetail()
  } catch {
    // 错误已由拦截器提示
  } finally {
    operating.value = false
  }
}

async function handleWithdraw() {
  if (!detail.value) return
  try {
    await ElMessageBox.confirm(
      '撤回后本轮未审结节点将终止流转，预算与发票占用立即释放；您可以修改后重新提交或作废。确定撤回吗？',
      '撤回报销单确认',
      { type: 'warning', confirmButtonText: '确认撤回', cancelButtonText: '取消' }
    )
  } catch {
    return
  }
  operating.value = true
  try {
    await request.post(`/claims/${claimId}/withdraw`)
    ElMessage.success('单据已撤回')
    await loadDetail()
  } catch {
    // 错误已由拦截器提示
  } finally {
    operating.value = false
  }
}

const actionDialog = computed<ActionDialogConfig>(() => {
  const d = detail.value
  const summary = d
    ? [
        { label: '报销单号', value: d.claimNo },
        { label: '报销事由', value: d.title },
        { label: '申请人', value: `${d.applicantName} · ${d.departmentName}` },
        { label: '报销金额', value: `¥ ${Number(d.totalAmount).toFixed(2)}`, highlight: true }
      ]
    : []

  switch (actionKind.value) {
    case 'review-approve':
      return {
        variant: 'approve',
        title: '确认审批通过',
        description: '请核对单据信息并输入确认词。确认后单据将推进到下一审批节点或进入财务打款环节。',
        confirmText: '确认同意',
        keyword: '同意',
        keywordLabel: '请输入「同意」以确认审批通过',
        summary,
        hint: '审批记录将同步写入单据并通知下一处理人'
      }
    case 'review-reject':
      return {
        variant: 'reject',
        title: '确认驳回该报销单',
        description: '驳回后单据将退回申请人修改，本次审批终止；请确认驳回意见无误。',
        confirmText: '确认驳回',
        noteLabel: '驳回意见',
        note: reviewComment.value.trim(),
        summary,
        hint: '驳回原因将同步通知申请人'
      }
    case 'pay-confirm':
      return {
        variant: 'pay',
        title: '确认打款',
        description: '请确认已完成票据复核，打款后单据转为「已完成」并归档，不可撤回。',
        confirmText: '确认打款',
        keyword: '打款',
        keywordLabel: '请输入「打款」以确认打款',
        summary: summary.map((item) =>
          item.label === '报销金额' ? { ...item, label: '打款金额' } : item
        ),
        hint: '确认后将写入财务打款记录并通知申请人'
      }
    case 'pay-reject':
      return {
        variant: 'reject',
        title: '拒绝打款并退回修改',
        description: '拒绝后单据退回申请人「已驳回」，预算与发票占用立即释放，申请人可修改后重新提交。',
        confirmText: '确认拒绝打款',
        reasonRequired: true,
        reasonLabel: '拒绝打款原因',
        reasonPlaceholder: '请填写具体退回原因（必填，1~500 字）',
        summary,
        hint: '退回原因将同步通知申请人'
      }
    default:
      return {
        variant: 'approve',
        title: '',
        description: '',
        confirmText: '确认',
        summary,
        hint: ''
      }
  }
})

function closeActionDialog() {
  actionVisible.value = false
  actionKind.value = null
  actionReason.value = ''
}

function openReviewConfirm(approved: boolean) {
  if (!detail.value) return
  if (!approved && !reviewComment.value.trim()) {
    ElMessage.warning('驳回时必须填写审批意见（说明驳回原因）')
    return
  }
  actionReason.value = ''
  actionKind.value = approved ? 'review-approve' : 'review-reject'
  actionVisible.value = true
}

function openPayConfirm() {
  if (!detail.value) return
  actionReason.value = ''
  actionKind.value = 'pay-confirm'
  actionVisible.value = true
}

function openRejectPaymentConfirm() {
  if (!detail.value) return
  actionReason.value = ''
  actionKind.value = 'pay-reject'
  actionVisible.value = true
}

async function handleActionConfirm() {
  const d = detail.value
  const kind = actionKind.value
  if (!d || !kind || operating.value) return

  operating.value = true
  try {
    if (kind === 'review-approve' || kind === 'review-reject') {
      await request.post(`/approvals/${claimId}`, {
        action: kind === 'review-approve' ? 'Approved' : 'Rejected',
        comment: reviewComment.value.trim(),
        version: d.version
      })
      ElMessage.success(kind === 'review-approve' ? '审批通过成功' : '已驳回该报销单')
      reviewComment.value = ''
    } else if (kind === 'pay-confirm') {
      await request.post(`/finance/payments/${claimId}/confirm`, { version: d.version })
      ElMessage.success('确认打款成功，单据已完成归档')
    } else {
      const reason = actionReason.value.trim()
      if (!reason) {
        ElMessage.warning('请填写拒绝打款原因')
        return
      }
      await request.post(`/finance/payments/${claimId}/reject`, {
        version: d.version,
        comment: reason
      })
      ElMessage.success('已拒绝打款，单据退回申请人修改')
    }
    closeActionDialog()
    await loadDetail()
  } catch {
    // 发生并发冲突或状态变化时关闭弹窗并刷新最新状态
    closeActionDialog()
    await loadDetail()
  } finally {
    operating.value = false
  }
}

async function handleDelete() {
  if (!detail.value) return
  try {
    await ElMessageBox.confirm(
      `确定删除草稿「${detail.value.claimNo}」吗？明细数据将一并删除且不可恢复。`,
      '删除草稿确认',
      { type: 'warning', confirmButtonText: '确认删除', cancelButtonText: '取消' }
    )
  } catch {
    return
  }
  operating.value = true
  try {
    await request.delete(`/claims/${claimId}`)
    ElMessage.success('草稿已删除')
    router.replace('/claims/my')
  } catch {
    // 错误已由拦截器提示
  } finally {
    operating.value = false
  }
}

async function handleVoid() {
  if (!detail.value) return
  try {
    await ElMessageBox.confirm(
      '作废后单据将成为终态，不能再修改或重新提交，是否确认作废？',
      '作废单据确认',
      { type: 'warning', confirmButtonText: '确认作废', cancelButtonText: '取消' }
    )
  } catch {
    return
  }
  operating.value = true
  try {
    await request.post(`/claims/${claimId}/cancel`)
    ElMessage.success('单据已作废')
    await loadDetail()
  } catch {
    // 错误已由拦截器提示
  } finally {
    operating.value = false
  }
}

async function customUpload(options: UploadRequestOptions) {
  const file = options.file as File
  if (file.size > 5 * 1024 * 1024) {
    ElMessage.warning('附件大小不能超过 5MB')
    options.onError?.(new Error('文件超过 5MB') as never)
    return
  }
  if (!detail.value) return

  uploading.value = true
  const formData = new FormData()
  formData.append('file', file)
  formData.append('version', String(detail.value.version))

  try {
    const res = await request.post(`/claims/${claimId}/attachments`, formData)
    options.onSuccess?.(res.data as never)
    ElMessage.success('附件上传成功')
    await loadDetail()
  } catch (err) {
    options.onError?.(err as never)
  } finally {
    uploading.value = false
  }
}

async function fetchAttachmentBlob(att: AttachmentInfo): Promise<Blob | null> {
  try {
    const res = await request.get(`/attachments/${att.id}/download`, { responseType: 'blob' })
    return new Blob([res.data as BlobPart], { type: att.contentType })
  } catch {
    ElMessage.error('附件获取失败或您无权查看')
    return null
  }
}

async function previewAttachment(att: AttachmentInfo) {
  const blob = await fetchAttachmentBlob(att)
  if (!blob) return
  const url = URL.createObjectURL(blob)
  const w = window.open(url, '_blank')
  if (!w) ElMessage.warning('浏览器拦截了新窗口，请允许弹出窗口或改用下载查看')
  setTimeout(() => URL.revokeObjectURL(url), 60000)
}

async function downloadAttachment(att: AttachmentInfo) {
  const blob = await fetchAttachmentBlob(att)
  if (!blob) return
  const url = URL.createObjectURL(blob)
  const a = document.createElement('a')
  a.href = url
  a.download = att.originalFileName
  document.body.appendChild(a)
  a.click()
  a.remove()
  setTimeout(() => URL.revokeObjectURL(url), 5000)
}

async function deleteAttachment(att: AttachmentInfo) {
  if (!detail.value) return
  try {
    await ElMessageBox.confirm(`确定删除附件「${att.originalFileName}」吗？`, '删除附件', {
      type: 'warning',
      confirmButtonText: '删除',
      cancelButtonText: '取消'
    })
  } catch {
    return
  }
  try {
    await request.delete(`/attachments/${att.id}`, { params: { version: detail.value.version } })
    ElMessage.success('附件已删除')
    await loadDetail()
  } catch {
    // 错误已由拦截器提示
  }
}

onMounted(loadDetail)
</script>

<template>
  <div v-loading="loading">
    <template v-if="detail">
      <div class="detail-header">
        <div>
          <span style="font-size: 18px; font-weight: 600; margin-right: 10px">{{ detail.title }}</span>
          <el-tag :type="statusTagType(detail.status)" effect="dark">{{ detail.statusLabel }}</el-tag>
        </div>
        <div class="detail-actions">
          <el-button @click="router.push('/claims/my')">返回列表</el-button>
          <el-button v-if="canSubmit" type="primary" :loading="operating" @click="handleSubmit">
            {{ submitLabel }}
          </el-button>
          <el-button v-if="canWithdraw" type="warning" plain :loading="operating" @click="handleWithdraw">撤回</el-button>
          <el-button v-if="canPay" type="danger" plain :loading="operating" @click="openRejectPaymentConfirm">拒绝打款</el-button>
          <el-button v-if="canPay" type="success" :loading="operating" @click="openPayConfirm">确认打款</el-button>
          <el-button v-if="canEdit" type="primary" plain @click="router.push(`/claims/edit/${detail.id}`)">修改明细</el-button>
          <el-button v-if="canDelete" type="danger" plain :loading="operating" @click="handleDelete">删除草稿</el-button>
          <el-button v-if="canVoid" type="warning" plain :loading="operating" @click="handleVoid">作废单据</el-button>
        </div>
      </div>

      <el-alert
        v-if="detail.status === 'Rejected'"
        type="error"
        :closable="false"
        show-icon
        style="margin-bottom: 16px"
        :title="isPaymentRejected
          ? `财务打款复核已拒绝并退回（具体原因见下方审批记录）。您可点击「修改明细」调整后重新提交（将开启第 ${detail.currentRound + 1} 轮新审批链），或选择作废单据。`
          : `本单已被驳回（第 ${detail.currentStep} 节点）。您可点击「修改明细」调整后重新提交（将开启第 ${detail.currentRound + 1} 轮新审批链），或选择作废单据。`"
      />
      <el-alert
        v-if="detail.status === 'AuditRejected'"
        type="error"
        :closable="false"
        show-icon
        style="margin-bottom: 16px"
        title="本单已完成打款后被事后稽核认定造假并驳回（终态）：不可修改、不可重新提交，也不可撤回或作废。预算占用已释放、发票号继续锁定防止重复报销，请查看下方审批记录中的稽核意见并配合追回已支付款项。"
      />
      <el-alert
        v-if="detail.status === 'Completed'"
        type="info"
        :closable="false"
        show-icon
        style="margin-bottom: 16px"
        title="本单已打款归档，但归档后仍可能被财务或管理员抽查稽核：稽核通过会追加审计记录；如认定造假将转为「已稽核驳回」并追回款项。"
      />
      <el-alert
        v-if="canPay"
        type="info"
        :closable="false"
        show-icon
        style="margin-bottom: 16px"
        title="审批已全部通过，待财务打款复核：核对下方发票明细与附件无误后执行「确认打款」；若票据不合规，可填写原因点击「拒绝打款」退回申请人修改。"
      />

      <el-card v-if="canReview" class="review-card">
        <template #header>
          <div class="review-head">
            <span style="font-weight: 600; color: #1f3a5f">当前待您审批（第 {{ detail.currentStep }} 级 · {{ detail.currentApproverRoleLabel }}节点）</span>
            <span class="review-hint">同意需输入“同意”二次确认；驳回需填写意见并再次确认</span>
          </div>
        </template>
        <el-input
          v-model="reviewComment"
          type="textarea"
          :rows="3"
          maxlength="500"
          show-word-limit
          placeholder="请输入审批意见（同意时可填写补充说明，驳回时必填驳回原因）"
          style="margin-bottom: 14px"
        />
        <div style="display: flex; gap: 12px; justify-content: flex-end">
          <el-button type="danger" :loading="operating" @click="openReviewConfirm(false)">驳回</el-button>
          <el-button type="success" :loading="operating" @click="openReviewConfirm(true)">审批通过</el-button>
        </div>
      </el-card>

      <el-card class="info-card" style="margin-bottom: 16px">
        <template #header><span>基本信息</span></template>

        <!-- 手机端：卡片式信息布局，避免三列表格把标签挤成竖排 -->
        <div v-if="isMobile" class="info-mobile">
          <div class="info-hero">
            <div class="info-hero-main">
              <div class="info-hero-label">报销总额（元）</div>
              <div class="info-hero-amount">¥ {{ detail.totalAmount.toFixed(2) }}</div>
            </div>
            <div class="info-hero-side">
              <div class="info-hero-label">税额合计（元）</div>
              <div class="info-hero-tax">¥ {{ detail.totalTaxAmount.toFixed(2) }}</div>
            </div>
          </div>

          <div class="info-section">
            <div class="info-section-title">申请信息</div>
            <div class="info-row">
              <span class="info-label">报销单号</span>
              <span class="info-value info-value-mono">{{ detail.claimNo }}</span>
            </div>
            <div class="info-row">
              <span class="info-label">申请人</span>
              <span class="info-value">{{ detail.applicantName }}</span>
            </div>
            <div class="info-row">
              <span class="info-label">所属部门</span>
              <span class="info-value">{{ detail.departmentName }}</span>
            </div>
            <div class="info-row">
              <span class="info-label">主费用科目</span>
              <span class="info-value">{{ detail.categoryName }}</span>
            </div>
          </div>

          <div class="info-section">
            <div class="info-section-title">审批信息</div>
            <div class="info-row">
              <span class="info-label">审批轮次</span>
              <span class="info-value">第 {{ detail.currentRound }} 轮</span>
            </div>
            <div class="info-row">
              <span class="info-label">预算占用月份</span>
              <span class="info-value">{{ detail.budgetMonth || '-' }}</span>
            </div>
            <div class="info-row info-row-block">
              <span class="info-label">审批进度</span>
              <div class="info-progress">
                <span v-if="detail.status === 'Draft'">未提交审批</span>
                <span v-else-if="isPaymentRejected">第 {{ detail.currentRound }} 轮 · 财务打款复核退回</span>
                <span v-else-if="detail.status === 'AuditRejected'">第 {{ detail.currentRound }} 轮 · 事后稽核造假驳回</span>
                <span v-else-if="detail.status === 'Completed'">第 {{ detail.currentRound }} 轮 · 已归档（可事后稽核）</span>
                <span v-else>第 {{ detail.currentRound }} 轮 · 第 {{ detail.currentStep }} 节点</span>
                <span v-if="detail.currentApproverRoleLabel">（待 {{ detail.currentApproverRoleLabel }} 处理）</span>
              </div>
            </div>
          </div>

          <div class="info-section">
            <div class="info-section-title">时间信息</div>
            <div class="info-row">
              <span class="info-label">创建时间</span>
              <span class="info-value info-value-time">{{ formatDateTime(detail.createdAt) }}</span>
            </div>
            <div class="info-row">
              <span class="info-label">提交时间</span>
              <span class="info-value info-value-time">{{ formatDateTime(detail.submittedAt) }}</span>
            </div>
            <div class="info-row">
              <span class="info-label">完成时间</span>
              <span class="info-value info-value-time">{{ formatDateTime(detail.completedAt) }}</span>
            </div>
          </div>

          <div class="info-remark">
            <div class="info-label">备注说明</div>
            <div class="info-remark-text" :class="{ 'is-empty': !detail.remark }">
              {{ detail.remark || '无' }}
            </div>
          </div>
        </div>

        <!-- 桌面端：保留三列表格 -->
        <el-descriptions v-else :column="3" border>
          <el-descriptions-item label="报销单号">{{ detail.claimNo }}</el-descriptions-item>
          <el-descriptions-item label="申请人">{{ detail.applicantName }}</el-descriptions-item>
          <el-descriptions-item label="所属部门">{{ detail.departmentName }}</el-descriptions-item>
          <el-descriptions-item label="主费用科目">{{ detail.categoryName }}</el-descriptions-item>
          <el-descriptions-item label="报销总额">
            <b style="color: #f56c6c">¥ {{ detail.totalAmount.toFixed(2) }}</b>
          </el-descriptions-item>
          <el-descriptions-item label="税额合计">¥ {{ detail.totalTaxAmount.toFixed(2) }}</el-descriptions-item>
          <el-descriptions-item label="审批进度">
            <span v-if="detail.status === 'Draft'">未提交审批</span>
            <span v-else-if="isPaymentRejected">第 {{ detail.currentRound }} 轮 · 财务打款复核退回</span>
            <span v-else-if="detail.status === 'AuditRejected'">第 {{ detail.currentRound }} 轮 · 事后稽核造假驳回</span>
            <span v-else-if="detail.status === 'Completed'">第 {{ detail.currentRound }} 轮 · 已归档（可事后稽核）</span>
            <span v-else>第 {{ detail.currentRound }} 轮 · 第 {{ detail.currentStep }} 节点</span>
            <span v-if="detail.currentApproverRoleLabel">（待 {{ detail.currentApproverRoleLabel }} 处理）</span>
          </el-descriptions-item>
          <el-descriptions-item label="预算占用月份">{{ detail.budgetMonth || '-' }}</el-descriptions-item>
          <el-descriptions-item label="审批轮次">第 {{ detail.currentRound }} 轮</el-descriptions-item>
          <el-descriptions-item label="创建时间">{{ formatDateTime(detail.createdAt) }}</el-descriptions-item>
          <el-descriptions-item label="提交时间">{{ formatDateTime(detail.submittedAt) }}</el-descriptions-item>
          <el-descriptions-item label="完成时间">{{ formatDateTime(detail.completedAt) }}</el-descriptions-item>
          <el-descriptions-item label="备注说明" :span="3">{{ detail.remark || '-' }}</el-descriptions-item>
        </el-descriptions>
      </el-card>

      <el-card class="flow-card">
        <template #header>
          <div class="flow-card-header">
            <div class="flow-card-title-group">
              <span class="flow-card-title">审批流程记录</span>
              <span v-if="detail.status !== 'Draft'" class="flow-round-chip">第 {{ detail.currentRound }} 轮</span>
            </div>
            <span class="flow-summary" :class="`is-${flowSummary.tone}`">
              <span class="flow-summary-dot"></span>{{ flowSummary.text }}
            </span>
          </div>
        </template>

        <div v-if="flowGroups.every((g) => g.nodes.length === 0)" class="flow-empty">
          <el-icon :size="20"><Clock /></el-icon>
          <span>草稿尚未提交审批，提交后将在这里展示审批流程与审批人信息</span>
        </div>

        <div
          v-for="group in flowGroups"
          :key="group.round"
          class="flow-group"
          :class="{ 'is-history': !group.isCurrent }"
        >
          <div v-if="flowGroups.length > 1" class="flow-group-label">
            <span>第 {{ group.round }} 轮</span>
            <span class="flow-group-tag">{{ group.isCurrent ? '当前轮次' : '历史记录' }}</span>
          </div>

          <div v-if="group.nodes.length" class="flow-timeline">
            <div
              v-for="(node, index) in group.nodes"
              :key="node.key"
              class="flow-item"
              :class="[`is-${node.state}`, { 'is-current': node.state === 'active' }]"
            >
              <div class="flow-rail" aria-hidden="true">
                <div class="flow-dot">
                  <el-icon v-if="node.state === 'done'"><Check /></el-icon>
                  <el-icon v-else-if="node.state === 'error'"><Close /></el-icon>
                  <span v-else-if="node.state === 'active'" class="flow-dot-core"></span>
                </div>
                <div v-if="index < group.nodes.length - 1" class="flow-line"></div>
              </div>

              <div class="flow-content">
                <div class="flow-head">
                  <div class="flow-title-group">
                    <span class="flow-title">{{ node.title }}</span>
                    <span v-if="node.roleLabel" class="flow-role">{{ node.roleLabel }}</span>
                    <span class="flow-result">{{ node.resultText }}</span>
                  </div>
                  <span v-if="node.time" class="flow-time" :title="node.fullTime || node.time">{{ node.time }}</span>
                </div>
                <div v-if="node.actorText" class="flow-actor">{{ node.actorText }}</div>
                <div v-if="node.comment !== undefined" class="flow-comment">
                  <span class="flow-comment-label">{{ node.commentLabel || '审批意见' }}：</span>{{ node.comment || '无' }}
                </div>
              </div>
            </div>
          </div>
        </div>
      </el-card>

      <el-card style="margin-bottom: 16px">
        <template #header><span>发票与费用明细（{{ detail.items.length }} 条）</span></template>
        <!-- 手机/窄屏：每张发票一张卡片，避免宽表格横向滚动 -->
        <div v-if="isMobile" class="mobile-card-list">
          <article v-for="(item, idx) in detail.items" :key="item.id" class="mobile-card">
            <div class="mobile-card-head">
              <div class="mobile-card-title">#{{ idx + 1 }} · {{ item.invoiceNo }}</div>
              <span class="item-amount">¥ {{ item.amount.toFixed(2) }}</span>
            </div>
            <div class="mobile-card-rows">
              <div class="mobile-card-row">
                <span>开票日期</span>
                <span>{{ toDateOnly(item.invoiceDate) }}</span>
              </div>
              <div class="mobile-card-row">
                <span>费用科目</span>
                <span>{{ item.categoryName }}</span>
              </div>
              <div class="mobile-card-row">
                <span>税率</span>
                <span>{{ formatTaxRate(item.taxRate) }}</span>
              </div>
              <div class="mobile-card-row">
                <span>税额</span>
                <span>¥ {{ item.taxAmount.toFixed(2) }}</span>
              </div>
            </div>
            <div v-if="item.description" class="mobile-card-block">
              <span class="mobile-card-block-label">事由说明</span>
              <span class="mobile-card-block-text">{{ item.description }}</span>
            </div>
          </article>
        </div>
        <el-table v-else :data="detail.items" border stripe>
          <el-table-column type="index" label="#" width="50" align="center" />
          <el-table-column prop="invoiceNo" label="发票号码" min-width="150" />
          <el-table-column label="开票日期" width="120">
            <template #default="{ row }">{{ toDateOnly(row.invoiceDate) }}</template>
          </el-table-column>
          <el-table-column prop="categoryName" label="费用科目" width="120" />
          <el-table-column label="含税金额（元）" width="130" align="right">
            <template #default="{ row }">{{ row.amount.toFixed(2) }}</template>
          </el-table-column>
          <el-table-column label="税率" width="80" align="center">
            <template #default="{ row }">{{ formatTaxRate(row.taxRate) }}</template>
          </el-table-column>
          <el-table-column label="税额（元）" width="110" align="right">
            <template #default="{ row }">{{ row.taxAmount.toFixed(2) }}</template>
          </el-table-column>
          <el-table-column prop="description" label="事由说明" min-width="150" show-overflow-tooltip />
        </el-table>
      </el-card>

      <el-card style="margin-bottom: 16px">
        <template #header>
          <div class="attachments-head">
            <span>票据附件（{{ detail.attachments.length }} 个）</span>
            <div class="attachments-tools">
              <span v-if="!canManageAttachments" style="font-size: 12px; color: #909399">单据进入审批后附件已冻结</span>
              <el-upload
                v-if="canManageAttachments"
                :http-request="customUpload"
                :show-file-list="false"
                accept=".jpg,.jpeg,.png,.pdf"
              >
                <el-button type="primary" plain size="small" :loading="uploading">上传附件（图片/PDF ≤5MB）</el-button>
              </el-upload>
            </div>
          </div>
        </template>
        <!-- 手机/窄屏：附件卡片列表 -->
        <div v-if="isMobile" class="mobile-card-list">
          <el-empty v-if="detail.attachments.length === 0" :image-size="60" description="暂无附件材料" />
          <article v-for="att in detail.attachments" :key="att.id" class="mobile-card">
            <div class="mobile-card-head">
              <div class="mobile-card-title">{{ att.originalFileName }}</div>
              <span class="attachment-size">{{ (att.fileSize / 1024).toFixed(1) }} KB</span>
            </div>
            <div class="mobile-card-rows">
              <div class="mobile-card-row">
                <span>上传时间</span>
                <span>{{ formatDateTime(att.uploadedAt) }}</span>
              </div>
            </div>
            <div class="mobile-card-actions">
              <el-button size="small" type="primary" plain @click="previewAttachment(att)">预览</el-button>
              <el-button size="small" @click="downloadAttachment(att)">下载</el-button>
              <el-button v-if="canManageAttachments" size="small" type="danger" plain @click="deleteAttachment(att)">
                删除
              </el-button>
            </div>
          </article>
        </div>
        <el-table v-else :data="detail.attachments" border stripe size="small">
          <el-table-column prop="originalFileName" label="文件名称" min-width="240" show-overflow-tooltip />
          <el-table-column label="大小" width="110">
            <template #default="{ row }">{{ (row.fileSize / 1024).toFixed(1) }} KB</template>
          </el-table-column>
          <el-table-column label="上传时间" width="180">
            <template #default="{ row }">{{ formatDateTime(row.uploadedAt) }}</template>
          </el-table-column>
          <el-table-column label="操作" width="200" align="center">
            <template #default="{ row }">
              <el-button link type="primary" @click="previewAttachment(row)">预览</el-button>
              <el-button link type="primary" @click="downloadAttachment(row)">下载</el-button>
              <el-button v-if="canManageAttachments" link type="danger" @click="deleteAttachment(row)">删除</el-button>
            </template>
          </el-table-column>
          <template #empty>
            <el-empty :image-size="60" description="暂无附件材料" />
          </template>
        </el-table>
      </el-card>

    </template>

    <el-card v-else-if="!loading">
      <el-result icon="warning" title="无法查看该报销单" :sub-title="loadError || '单据不存在或您没有查看权限'">
        <template #extra>
          <el-button type="primary" @click="router.push('/claims/my')">返回我的报销</el-button>
        </template>
      </el-result>
    </el-card>

    <ActionConfirmDialog
      v-model="actionVisible"
      v-model:reason="actionReason"
      :variant="actionDialog.variant"
      :title="actionDialog.title"
      :description="actionDialog.description"
      :confirm-text="actionDialog.confirmText"
      :loading="operating"
      :confirm-keyword="actionDialog.keyword"
      :keyword-label="actionDialog.keywordLabel"
      :reason-required="actionDialog.reasonRequired"
      :reason-label="actionDialog.reasonLabel"
      :reason-placeholder="actionDialog.reasonPlaceholder"
      :note-label="actionDialog.noteLabel"
      :note="actionDialog.note"
      :summary="actionDialog.summary"
      :hint="actionDialog.hint"
      @confirm="handleActionConfirm"
      @cancel="closeActionDialog"
    />
  </div>
</template>

<style scoped>
.review-card {
  margin-bottom: 16px;
  border: 1px solid #409eff;
  box-shadow: 0 2px 12px rgba(64, 158, 255, 0.08);
}

/* ---------- 审批流程时间线 ---------- */
.flow-card {
  margin-bottom: 16px;
}

.flow-card-header {
  display: flex;
  align-items: center;
  justify-content: space-between;
  flex-wrap: wrap;
  gap: 8px 12px;
}

.flow-card-title-group {
  display: flex;
  align-items: center;
  gap: 8px;
  min-width: 0;
}

.flow-card-title {
  color: #0f172a;
  font-size: 16px;
  font-weight: 700;
  line-height: 1.4;
}

.flow-round-chip {
  padding: 2px 8px;
  border-radius: 4px;
  background: #f1f5f9;
  color: #475569;
  font-size: 11.5px;
  font-weight: 500;
  line-height: 1.6;
  white-space: nowrap;
}

.flow-summary {
  display: inline-flex;
  align-items: center;
  gap: 6px;
  padding: 3px 10px;
  border-radius: 999px;
  font-size: 12px;
  font-weight: 500;
  line-height: 1.6;
  white-space: nowrap;
}

.flow-summary-dot {
  width: 6px;
  height: 6px;
  border-radius: 50%;
  background: currentColor;
  flex-shrink: 0;
}

.flow-summary.is-active {
  background: #eff6ff;
  color: #1d4ed8;
}

.flow-summary.is-done {
  background: #f0fdf4;
  color: #15803d;
}

.flow-summary.is-error {
  background: #fef2f2;
  color: #b91c1c;
}

.flow-summary.is-muted {
  background: #f1f5f9;
  color: #64748b;
}

.flow-empty {
  display: flex;
  align-items: center;
  gap: 8px;
  padding: 14px;
  border: 1px dashed #cbd5e1;
  border-radius: 8px;
  background: #f8fafc;
  color: #64748b;
  font-size: 13px;
  line-height: 1.6;
}

.flow-group + .flow-group {
  margin-top: 18px;
}

.flow-group-label {
  display: flex;
  align-items: center;
  gap: 8px;
  margin-bottom: 10px;
  color: #475569;
  font-size: 12.5px;
  font-weight: 600;
}

.flow-group.is-history {
  padding: 12px 12px 6px;
  border: 1px solid #e8edf4;
  border-radius: 8px;
  background: #f8fafc;
}

.flow-group.is-history .flow-group-label {
  margin-bottom: 8px;
  padding-bottom: 8px;
  border-bottom: 1px solid #e2e8f0;
  color: #64748b;
}

.flow-group-tag {
  padding: 1px 6px;
  border-radius: 4px;
  background: #f1f5f9;
  color: #64748b;
  font-size: 11px;
  font-weight: 500;
}

.flow-group.is-history .flow-title {
  color: #334155;
  font-weight: 500;
}

.flow-timeline {
  display: flex;
  flex-direction: column;
}

.flow-item {
  display: flex;
  align-items: stretch;
  gap: 12px;
  margin: 0 -10px;
  padding: 8px 10px 12px;
  border: 1px solid transparent;
  border-radius: 8px;
}

.flow-item:last-child {
  padding-bottom: 8px;
}

.flow-item.is-current {
  border-color: #bfdbfe;
  background: #eff6ff;
}

.flow-rail {
  display: flex;
  flex-direction: column;
  align-items: center;
  width: 24px;
  flex-shrink: 0;
}

.flow-dot {
  display: flex;
  align-items: center;
  justify-content: center;
  width: 24px;
  height: 24px;
  margin-top: 1px;
  border: 2px solid #cbd5e1;
  border-radius: 50%;
  background: #ffffff;
  color: #ffffff;
  flex-shrink: 0;
  box-sizing: border-box;
}

.flow-dot .el-icon {
  font-size: 14px;
}

.flow-dot-core {
  width: 8px;
  height: 8px;
  border-radius: 50%;
  background: #ffffff;
}

.flow-line {
  flex: 1;
  width: 2px;
  min-height: 16px;
  margin-top: 4px;
  border-radius: 1px;
  background: #e2e8f0;
}

.flow-item.is-done .flow-dot {
  border-color: #16a34a;
  background: #f0fdf4;
  color: #16a34a;
}

.flow-item.is-done .flow-line {
  background: #bbf7d0;
}

.flow-item.is-error .flow-dot {
  border-color: #dc2626;
  background: #fef2f2;
  color: #dc2626;
}

.flow-item.is-active .flow-dot {
  border-color: #1d4ed8;
  background: #1d4ed8;
  box-shadow: 0 0 0 4px rgba(29, 78, 216, 0.14);
}

.flow-item.is-skipped .flow-dot {
  position: relative;
  border-style: dashed;
  border-color: #cbd5e1;
  background: #f8fafc;
}

.flow-item.is-skipped .flow-dot::after {
  content: '';
  width: 8px;
  height: 2px;
  border-radius: 1px;
  background: #94a3b8;
}

.flow-content {
  flex: 1;
  min-width: 0;
  padding-top: 1px;
}

.flow-head {
  display: flex;
  align-items: flex-start;
  justify-content: space-between;
  flex-wrap: wrap;
  gap: 6px 10px;
}

.flow-title-group {
  display: flex;
  align-items: center;
  flex-wrap: wrap;
  gap: 6px 8px;
  min-width: 0;
}

.flow-title {
  color: #0f172a;
  font-size: 14px;
  font-weight: 600;
  line-height: 1.5;
  word-break: break-word;
}

.flow-item.is-active .flow-title {
  color: #1d4ed8;
}

.flow-item.is-error .flow-title {
  color: #b91c1c;
}

.flow-item.is-wait .flow-title,
.flow-item.is-skipped .flow-title {
  color: #64748b;
  font-weight: 500;
}

.flow-role {
  display: inline-flex;
  align-items: center;
  padding: 1px 7px;
  border: 1px solid #e2e8f0;
  border-radius: 4px;
  background: #f8fafc;
  color: #475569;
  font-size: 11.5px;
  font-weight: 500;
  line-height: 1.55;
  white-space: nowrap;
}

.flow-item.is-active .flow-role {
  border-color: #bfdbfe;
  background: #ffffff;
  color: #1d4ed8;
}

.flow-item.is-error .flow-role {
  border-color: #fecaca;
  background: #ffffff;
  color: #b91c1c;
}

.flow-result {
  font-size: 12.5px;
  font-weight: 600;
  line-height: 1.6;
  white-space: nowrap;
}

.flow-item.is-done .flow-result {
  color: #15803d;
}

.flow-item.is-active .flow-result {
  color: #1d4ed8;
}

.flow-item.is-error .flow-result {
  color: #dc2626;
}

.flow-item.is-wait .flow-result,
.flow-item.is-skipped .flow-result {
  color: #94a3b8;
  font-weight: 500;
}

.flow-time {
  margin-left: auto;
  flex-shrink: 0;
  color: #94a3b8;
  font-size: 12px;
  line-height: 1.6;
  white-space: nowrap;
  font-variant-numeric: tabular-nums;
}

.flow-item.is-active .flow-time {
  color: #1d4ed8;
}

.flow-actor {
  margin-top: 2px;
  color: #64748b;
  font-size: 12.5px;
  line-height: 1.5;
}

.flow-comment {
  margin-top: 8px;
  padding: 8px 10px;
  border: 1px solid #eef2f7;
  border-radius: 6px;
  background: #f8fafc;
  color: #475569;
  font-size: 12.5px;
  line-height: 1.65;
  white-space: pre-wrap;
  word-break: break-word;
}

.flow-comment-label {
  color: #64748b;
}

.flow-item.is-active .flow-comment {
  border-color: #dbeafe;
  background: #ffffff;
  color: #334155;
}

.flow-item.is-error .flow-comment {
  border-color: #fecaca;
  background: #fef2f2;
  color: #7f1d1d;
}

.flow-item.is-error .flow-comment-label {
  color: #b91c1c;
}

@media (max-width: 768px) {
  .flow-card :deep(.el-card__header) {
    padding: 12px 14px;
  }

  .flow-card :deep(.el-card__body) {
    padding: 14px;
  }

  .flow-card-title {
    font-size: 15px;
  }

  .flow-item {
    gap: 10px;
    margin: 0 -8px;
    padding: 8px 8px 12px;
  }

  .flow-title {
    font-size: 13.5px;
  }

  .flow-role {
    padding: 1px 6px;
    font-size: 11px;
  }

  .flow-result {
    font-size: 12px;
  }

  .flow-time {
    font-size: 11.5px;
  }

  .flow-actor {
    font-size: 12px;
  }

  .flow-comment {
    padding: 7px 9px;
    font-size: 12px;
  }
}

/* ---------- 手机端基本信息卡片 ---------- */
.info-mobile {
  display: flex;
  flex-direction: column;
}

.info-hero {
  display: flex;
  align-items: stretch;
  justify-content: space-between;
  gap: 14px;
  padding: 14px 16px;
  border: 1px solid #dbeafe;
  border-radius: 10px;
  background: #f5f9ff;
}

.info-hero-main {
  min-width: 0;
}

.info-hero-side {
  display: flex;
  flex-direction: column;
  justify-content: center;
  flex-shrink: 0;
  padding-left: 14px;
  border-left: 1px solid #dbeafe;
  text-align: right;
}

.info-hero-label {
  color: #64748b;
  font-size: 12px;
  line-height: 1.45;
}

.info-hero-amount {
  margin-top: 4px;
  color: #dc2626;
  font-size: clamp(20px, 6vw, 25px);
  font-weight: 700;
  line-height: 1.2;
  letter-spacing: 0;
  font-variant-numeric: tabular-nums;
  overflow-wrap: anywhere;
}

.info-hero-tax {
  margin-top: 6px;
  color: #0f172a;
  font-size: 15px;
  font-weight: 600;
  line-height: 1.3;
  font-variant-numeric: tabular-nums;
  white-space: nowrap;
}

.info-section {
  margin-top: 14px;
  padding-top: 12px;
  border-top: 1px solid #eef2f7;
}

.info-section-title {
  margin-bottom: 4px;
  color: #1d4ed8;
  font-size: 12px;
  font-weight: 600;
  line-height: 1.5;
  letter-spacing: 0.4px;
}

.info-row {
  display: flex;
  align-items: flex-start;
  justify-content: space-between;
  gap: 14px;
  padding: 6px 0;
  font-size: 13.5px;
  line-height: 1.6;
}

.info-label {
  flex-shrink: 0;
  width: 88px;
  color: #64748b;
}

.info-value {
  flex: 1;
  min-width: 0;
  color: #0f172a;
  font-weight: 500;
  text-align: right;
  word-break: break-word;
}

.info-value-mono {
  font-variant-numeric: tabular-nums;
  letter-spacing: 0.2px;
}

.info-value-time {
  font-size: 13px;
  font-variant-numeric: tabular-nums;
}

.info-row-block {
  flex-direction: column;
  gap: 6px;
}

.info-row-block .info-label {
  width: auto;
}

.info-progress {
  width: 100%;
  padding: 9px 11px;
  border: 1px solid #e8eef7;
  border-radius: 8px;
  background: #f8fafc;
  color: #334155;
  font-size: 13px;
  line-height: 1.65;
  white-space: normal;
  overflow-wrap: anywhere;
  box-sizing: border-box;
}

.info-remark {
  margin-top: 14px;
  padding-top: 12px;
  border-top: 1px solid #eef2f7;
}

.info-remark .info-label {
  width: auto;
  margin-bottom: 6px;
  font-size: 12.5px;
}

.info-remark-text {
  padding: 10px 12px;
  border-radius: 8px;
  background: #f8fafc;
  color: #334155;
  font-size: 13px;
  line-height: 1.65;
  white-space: pre-wrap;
  word-break: break-word;
}

.info-remark-text.is-empty {
  color: #94a3b8;
}

@media (max-width: 768px) {
  .info-card :deep(.el-card__header) {
    padding: 12px 14px;
  }

  .info-card :deep(.el-card__body) {
    padding: 14px;
  }
}

/* ---------- 详情页窄屏操作区与卡片补充 ---------- */
.detail-header {
  margin-bottom: 16px;
  display: flex;
  justify-content: space-between;
  align-items: center;
  flex-wrap: wrap;
  gap: 12px;
}

.detail-actions {
  display: flex;
  flex-wrap: wrap;
  gap: 8px;
}

.detail-actions .el-button {
  margin-left: 0;
}

.review-head {
  display: flex;
  justify-content: space-between;
  align-items: center;
  gap: 8px;
  flex-wrap: wrap;
}

.review-hint {
  font-size: 12px;
  color: #909399;
  line-height: 1.5;
}

.attachments-head {
  display: flex;
  justify-content: space-between;
  align-items: center;
  gap: 10px;
  flex-wrap: wrap;
}

.attachments-tools {
  display: flex;
  align-items: center;
  gap: 10px;
  flex-wrap: wrap;
}

.item-amount {
  color: #dc2626;
  font-size: 16px;
  font-weight: 700;
  font-variant-numeric: tabular-nums;
  white-space: nowrap;
}

.attachment-size {
  color: #64748b;
  font-size: 12px;
  white-space: nowrap;
}

@media (max-width: 520px) {
  .detail-actions {
    width: 100%;
  }

  .detail-actions .el-button {
    flex: 1 1 calc(50% - 4px);
  }

  .attachments-tools {
    width: 100%;
  }

  .attachments-tools :deep(.el-button) {
    width: 100%;
  }
}
</style>
