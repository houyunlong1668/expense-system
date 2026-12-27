export interface ApiResult<T> {
  code: number
  message: string
  data: T
}

export interface UserInfo {
  id: number
  username: string
  realName: string
  role: string
  roleLabel: string
  departmentId: number
  departmentName: string
}

export interface LoginResponse {
  token: string
  expiresAt: string
  user: UserInfo
}

export interface DictItem {
  id: number
  code: string
  name: string
  defaultTaxRate: number
}

export interface ClaimSummary {
  id: number
  claimNo: string
  title: string
  totalAmount: number
  totalTaxAmount: number
  status: string
  statusLabel: string
  currentStep: number
  currentRound: number
  applicantName: string
  departmentName: string
  categoryName: string
  itemCount: number
  createdAt: string
  submittedAt: string | null
}

export interface ClaimItemPayload {
  invoiceNo: string
  invoiceDate: string
  categoryId: number
  amount: number
  taxRate: number
  description: string
}

export interface ClaimFormPayload {
  title: string
  categoryId: number
  remark: string
  items: ClaimItemPayload[]
}

export interface ClaimItemDetail {
  id: number
  invoiceNo: string
  invoiceDate: string
  categoryId: number
  categoryName: string
  amount: number
  taxRate: number
  taxAmount: number
  description: string
}

export interface AttachmentInfo {
  id: number
  originalFileName: string
  contentType: string
  fileSize: number
  uploadedAt: string
}

export interface ClaimApprovalStepInfo {
  stepNo: number
  approverRole: string
  approverRoleLabel: string
  nodeStatus: string
  nodeStatusLabel: string
  actedBy: number | null
  actedAt: string | null
}

export interface ApprovalRecordInfo {
  id: number
  round: number
  stepNo: number
  approverName: string
  approverRole: string
  approverRoleLabel: string
  action: string
  actionLabel: string
  comment: string
  createdAt: string
}

export interface ClaimDetail {
  id: number
  claimNo: string
  title: string
  totalAmount: number
  totalTaxAmount: number
  status: string
  statusLabel: string
  currentStep: number
  currentRound: number
  userId: number
  applicantName: string
  departmentId: number
  departmentName: string
  categoryId: number
  categoryName: string
  remark: string | null
  budgetMonth: string | null
  currentApproverRole: string | null
  currentApproverRoleLabel: string | null
  version: number
  createdAt: string
  updatedAt: string
  submittedAt: string | null
  completedAt: string | null
  items: ClaimItemDetail[]
  attachments: AttachmentInfo[]
  approvalSteps: ClaimApprovalStepInfo[]
  approvalRecords: ApprovalRecordInfo[]
}

export interface InvoiceConflict {
  invoiceNo: string
  activeClaimCount: number
}

export interface ApprovalHistoryItem {
  id: number
  claimId: number
  claimNo: string
  title: string
  applicantName: string
  departmentName: string
  totalAmount: number
  claimStatus: string
  claimStatusLabel: string
  round: number
  stepNo: number
  approverRole: string
  approverRoleLabel: string
  action: string
  actionLabel: string
  comment: string
  createdAt: string
}

export interface AppNotification {
  id: number
  title: string
  content: string
  relatedClaimId: number | null
  isRead: boolean
  createdAt: string
}

export interface NotificationListResult {
  items: AppNotification[]
  unreadCount: number
}

export interface DepartmentBudgetItem {
  budgetId: number | null
  departmentId: number
  departmentCode: string
  departmentName: string
  budgetAmount: number
  usedAmount: number
  remainingAmount: number
  usageRate: number
  claimCount: number
  carryoverAmount: number
  carryoverCount: number
}

export interface BudgetOverview {
  month: string
  totalBudget: number
  totalUsed: number
  totalRemaining: number
  totalUsageRate: number
  totalCarryoverAmount: number
  totalCarryoverCount: number
  items: DepartmentBudgetItem[]
}

export interface RuleStep {
  stepNo: number
  approverRole: string
  approverRoleLabel: string
}

export interface ApprovalRuleGroup {
  id: number
  name: string
  minAmount: number
  maxAmount: number | null
  priority: number
  isEnabled: boolean
  steps: RuleStep[]
}

export interface RuleStepPayload {
  stepNo: number
  approverRole: string
}

export interface RuleGroupPayload {
  name: string
  minAmount: number
  maxAmount: number | null
  priority: number
  isEnabled: boolean
  steps: RuleStepPayload[]
}

export interface AdminUser {
  id: number
  username: string
  realName: string
  role: string
  roleLabel: string
  departmentId: number
  departmentName: string
  isActive: boolean
  createdAt: string
}

export interface CreateUserPayload {
  username: string
  realName: string
  role: string
  departmentId: number
  password: string
}

export interface UpdateUserPayload {
  realName: string
  role: string
  departmentId: number
  isActive: boolean
}

export interface AdminCategory {
  id: number
  code: string
  name: string
  defaultTaxRate: number
  isEnabled: boolean
  sortOrder: number
}

export interface CreateCategoryPayload {
  code: string
  name: string
  defaultTaxRate: number
  sortOrder: number
  isEnabled: boolean
}

export interface UpdateCategoryPayload {
  name: string
  defaultTaxRate: number
  sortOrder: number
  isEnabled: boolean
}

export interface MonthlyTrendPoint {
  month: string
  amount: number
  taxAmount: number
  claimCount: number
}

export interface DepartmentRankItem {
  departmentId: number
  departmentName: string
  amount: number
  claimCount: number
}

export interface CategoryShareItem {
  categoryId: number
  categoryName: string
  amount: number
  ratio: number
}

export interface StatsOverview {
  months: number
  startMonth: string
  endMonth: string
  totalAmount: number
  totalTaxAmount: number
  totalClaimCount: number
  averageAmount: number
  monthlyTrend: MonthlyTrendPoint[]
  departmentRanking: DepartmentRankItem[]
  categoryShare: CategoryShareItem[]
}

export interface DashboardCounts {
  total: number
  draft: number
  pendingApproval: number
  pendingPayment: number
  completed: number
  rejected: number
  withdrawn: number
  cancelled: number
  auditRejected: number
  myPendingApproval: number
  myPendingPayment: number
  myEditableCount: number
}

export interface DashboardPrompt {
  key: string
  title: string
  description: string
  actionText: string
  targetPath: string
  tone: string
  count: number
}

export interface DashboardStep {
  stepNo: number
  approverRole: string
  approverRoleLabel: string
  nodeStatus: string
  nodeStatusLabel: string
  actedAt: string | null
}

export interface DashboardClaimProgress {
  id: number
  claimNo: string
  title: string
  applicantName: string
  departmentName: string
  totalAmount: number
  status: string
  statusLabel: string
  currentRound: number
  currentStep: number
  totalSteps: number
  currentApproverRole: string | null
  currentApproverRoleLabel: string | null
  progressHint: string
  actionable: boolean
  actionText: string | null
  submittedAt: string | null
  updatedAt: string
  approvalSteps: DashboardStep[]
}

export interface DashboardNotice {
  id: number
  title: string
  content: string
  relatedClaimId: number | null
  isRead: boolean
  createdAt: string
}

export interface AuditClaim {
  id: number
  claimNo: string
  title: string
  applicantName: string
  departmentName: string
  totalAmount: number
  claimStatus: string
  claimStatusLabel: string
  budgetMonth: string | null
  submittedAt: string | null
  completedAt: string | null
  updatedAt: string
  version: number
  auditStatus: string
  auditStatusLabel: string
  auditComment: string | null
  auditedAt: string | null
  auditorName: string | null
}

export interface DashboardOverview {
  role: string
  roleLabel: string
  scopeLabel: string
  greeting: string
  todoCount: number
  todoLabel: string
  todoHint: string
  counts: DashboardCounts
  pendingAmount: number
  completedAmount: number
  returnedAmount: number
  prompts: DashboardPrompt[]
  claims: DashboardClaimProgress[]
  notices: DashboardNotice[]
  unreadCount: number
  serverTime: string
}
