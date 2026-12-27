<script setup lang="ts">
import { computed, onMounted, ref, watch } from 'vue'
import { ElMessage } from 'element-plus'
import request from '../../utils/request'
import { formatDateTime } from '../../utils/format'
import { useIsMobile } from '../../utils/useIsMobile'
import { usePagination } from '../../utils/usePagination'
import { useUserStore } from '../../stores/user'
import type { AdminUser, CreateUserPayload, DictItem, UpdateUserPayload } from '../../types/api'

const userStore = useUserStore()
const isMobile = useIsMobile()

const roleOptions = [
  { value: 'Employee', label: '员工' },
  { value: 'DeptManager', label: '部门主管' },
  { value: 'Finance', label: '财务' },
  { value: 'Leader', label: '分管领导' },
  { value: 'Admin', label: '系统管理员' }
]

const users = ref<AdminUser[]>([])
const departments = ref<DictItem[]>([])
const loading = ref(false)
const keyword = ref('')
const roleFilter = ref('')

function roleLabel(role: string): string {
  return roleOptions.find((r) => r.value === role)?.label || role
}

function roleTagType(role: string): 'primary' | 'success' | 'warning' | 'danger' | 'info' {
  if (role === 'Admin') return 'danger'
  if (role === 'Finance') return 'warning'
  if (role === 'Leader') return 'success'
  if (role === 'DeptManager') return 'primary'
  return 'info'
}

const filteredUsers = computed(() => {
  const kw = keyword.value.trim().toLowerCase()
  return users.value.filter((u) => {
    const matchKw = !kw || u.username.toLowerCase().includes(kw) || u.realName.toLowerCase().includes(kw)
    const matchRole = !roleFilter.value || u.role === roleFilter.value
    return matchKw && matchRole
  })
})

const { page, total, paged: pagedUsers, pageSize } = usePagination(filteredUsers, 10)
watch([keyword, roleFilter], () => {
  page.value = 1
})

const activeCount = computed(() => users.value.filter((u) => u.isActive).length)

async function loadData() {
  loading.value = true
  try {
    const [userRes, deptRes] = await Promise.all([
      request.get('/admin/users'),
      request.get('/dictionaries/departments')
    ])
    users.value = (userRes.data as { data: AdminUser[] }).data
    departments.value = (deptRes.data as { data: DictItem[] }).data
  } catch {
    // 错误已由拦截器提示
  } finally {
    loading.value = false
  }
}

// ---------- 新增 / 编辑 ----------
const dialogVisible = ref(false)
const saving = ref(false)
const editingId = ref<number | null>(null)
const form = ref<{
  username: string
  realName: string
  role: string
  departmentId: number
  isActive: boolean
  password: string
}>({
  username: '',
  realName: '',
  role: 'Employee',
  departmentId: 0,
  isActive: true,
  password: ''
})

const isSelf = computed(() => editingId.value !== null && editingId.value === userStore.userInfo?.id)

function openCreate() {
  editingId.value = null
  form.value = {
    username: '',
    realName: '',
    role: 'Employee',
    departmentId: departments.value[0]?.id ?? 0,
    isActive: true,
    password: ''
  }
  dialogVisible.value = true
}

function openEdit(row: AdminUser) {
  editingId.value = row.id
  form.value = {
    username: row.username,
    realName: row.realName,
    role: row.role,
    departmentId: row.departmentId,
    isActive: row.isActive,
    password: ''
  }
  dialogVisible.value = true
}

async function handleSave() {
  const realName = form.value.realName.trim()
  if (!realName) {
    ElMessage.warning('请填写姓名')
    return
  }
  if (!form.value.role) {
    ElMessage.warning('请选择角色')
    return
  }
  if (!form.value.departmentId) {
    ElMessage.warning('请选择所属部门')
    return
  }

  if (editingId.value === null) {
    const username = form.value.username.trim()
    if (!/^[A-Za-z0-9_]{2,50}$/.test(username)) {
      ElMessage.warning('登录账号需为 2~50 位字母、数字或下划线')
      return
    }
    if (form.value.password.length < 6 || form.value.password.length > 50) {
      ElMessage.warning('初始密码长度需在 6~50 位之间')
      return
    }
  }

  saving.value = true
  try {
    if (editingId.value === null) {
      const payload: CreateUserPayload = {
        username: form.value.username.trim(),
        realName,
        role: form.value.role,
        departmentId: form.value.departmentId,
        password: form.value.password
      }
      await request.post('/admin/users', payload)
      ElMessage.success(`用户 ${payload.username} 创建成功`)
    } else {
      const payload: UpdateUserPayload = {
        realName,
        role: form.value.role,
        departmentId: form.value.departmentId,
        isActive: form.value.isActive
      }
      await request.put(`/admin/users/${editingId.value}`, payload)
      ElMessage.success('用户信息已保存')
    }
    dialogVisible.value = false
    await loadData()
  } catch {
    // 错误已由拦截器提示
  } finally {
    saving.value = false
  }
}

// ---------- 重置密码 ----------
const resetVisible = ref(false)
const resetSaving = ref(false)
const resetTarget = ref<AdminUser | null>(null)
const resetForm = ref({ newPassword: '', confirmPassword: '' })

function openReset(row: AdminUser) {
  resetTarget.value = row
  resetForm.value = { newPassword: '', confirmPassword: '' }
  resetVisible.value = true
}

async function handleReset() {
  if (!resetTarget.value) return
  if (resetForm.value.newPassword.length < 6 || resetForm.value.newPassword.length > 50) {
    ElMessage.warning('新密码长度需在 6~50 位之间')
    return
  }
  if (resetForm.value.newPassword !== resetForm.value.confirmPassword) {
    ElMessage.warning('两次输入的新密码不一致')
    return
  }

  resetSaving.value = true
  try {
    await request.post(`/admin/users/${resetTarget.value.id}/reset-password`, {
      newPassword: resetForm.value.newPassword
    })
    ElMessage.success(`已重置 ${resetTarget.value.realName} 的登录密码`)
    resetVisible.value = false
  } catch {
    // 错误已由拦截器提示
  } finally {
    resetSaving.value = false
  }
}

onMounted(loadData)
</script>

<template>
  <div>
    <el-alert
      title="用户管理说明"
      description="角色、所属部门或启用状态变更后，该用户已登录的旧 Token 会在下一次请求时立即失效，需要重新登录。系统会保护当前登录管理员自身不被停用/降权/调岗，并始终保留至少一名启用的系统管理员。"
      type="info"
      :closable="false"
      show-icon
      style="margin-bottom: 16px"
    />

    <el-card shadow="never">
      <div class="table-head">
        <div>
          <div class="table-title">系统用户（共 {{ users.length }} 人，启用 {{ activeCount }} 人）</div>
          <div class="table-sub">账号创建后不可修改；忘记密码时由管理员在此重置</div>
        </div>
        <div class="toolbar-right">
          <el-input v-model="keyword" class="filter-keyword" placeholder="搜索账号 / 姓名" clearable />
          <el-select v-model="roleFilter" class="filter-role" placeholder="全部角色" clearable>
            <el-option v-for="opt in roleOptions" :key="opt.value" :label="opt.label" :value="opt.value" />
          </el-select>
          <el-button type="primary" @click="openCreate">新增用户</el-button>
        </div>
      </div>

      <!-- 手机/窄屏：卡片列表 -->
      <div v-if="isMobile" v-loading="loading" class="mobile-card-list">
        <el-empty v-if="!loading && pagedUsers.length === 0" :image-size="70" description="没有符合条件的用户" />
        <article v-for="row in pagedUsers" :key="row.id" class="mobile-card">
          <div class="mobile-card-head">
            <div class="mobile-card-title">{{ row.realName }}</div>
            <el-tag :type="row.isActive ? 'success' : 'info'" size="small">{{ row.isActive ? '启用' : '停用' }}</el-tag>
          </div>

          <div class="mobile-card-rows">
            <div class="mobile-card-row">
              <span>登录账号</span>
              <span>{{ row.username }}</span>
            </div>
            <div class="mobile-card-row">
              <span>角色</span>
              <span>
                <el-tag :type="roleTagType(row.role)" size="small" effect="plain">
                  {{ row.roleLabel || roleLabel(row.role) }}
                </el-tag>
              </span>
            </div>
            <div class="mobile-card-row">
              <span>所属部门</span>
              <span>{{ row.departmentName }}</span>
            </div>
            <div class="mobile-card-row">
              <span>创建时间</span>
              <span>{{ formatDateTime(row.createdAt) }}</span>
            </div>
          </div>

          <div class="mobile-card-actions">
            <el-button type="primary" plain size="small" @click="openEdit(row)">编辑</el-button>
            <el-button type="warning" plain size="small" @click="openReset(row)">重置密码</el-button>
          </div>
        </article>
      </div>

      <!-- 桌面端：表格视图 -->
      <el-table v-else :data="pagedUsers" v-loading="loading" border stripe>
        <el-table-column prop="id" label="编号" width="70" align="center" />
        <el-table-column prop="username" label="登录账号" width="140" />
        <el-table-column prop="realName" label="姓名" min-width="130" />
        <el-table-column label="角色" width="120">
          <template #default="{ row }">
            <el-tag :type="roleTagType(row.role)" size="small" effect="plain">
              {{ row.roleLabel || roleLabel(row.role) }}
            </el-tag>
          </template>
        </el-table-column>
        <el-table-column prop="departmentName" label="所属部门" width="120" />
        <el-table-column label="状态" width="90" align="center">
          <template #default="{ row }">
            <el-tag :type="row.isActive ? 'success' : 'info'" size="small">{{ row.isActive ? '启用' : '停用' }}</el-tag>
          </template>
        </el-table-column>
        <el-table-column label="创建时间" width="170">
          <template #default="{ row }">{{ formatDateTime(row.createdAt) }}</template>
        </el-table-column>
        <el-table-column label="操作" width="170" align="center" fixed="right">
          <template #default="{ row }">
            <el-button type="primary" link @click="openEdit(row)">编辑</el-button>
            <el-button type="warning" link @click="openReset(row)">重置密码</el-button>
          </template>
        </el-table-column>

        <template #empty>
          <el-empty description="没有符合条件的用户" />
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
      :title="editingId === null ? '新增用户' : '编辑用户'"
      width="500px"
      :close-on-click-modal="false"
    >
      <el-alert
        v-if="isSelf"
        title="正在编辑当前登录账号：仅允许修改姓名，不能修改自己的角色、部门或启用状态"
        type="warning"
        :closable="false"
        show-icon
        style="margin-bottom: 14px"
      />

      <el-form :label-position="isMobile ? 'top' : 'right'" :label-width="isMobile ? 'auto' : '95px'">
        <el-form-item label="登录账号" required>
          <el-input v-model="form.username" :disabled="editingId !== null" maxlength="50" placeholder="2~50 位字母、数字或下划线" />
        </el-form-item>
        <el-form-item label="姓名" required>
          <el-input v-model="form.realName" maxlength="50" placeholder="请输入真实姓名" />
        </el-form-item>
        <el-form-item label="角色" required>
          <el-select v-model="form.role" :disabled="isSelf" style="width: 100%">
            <el-option v-for="opt in roleOptions" :key="opt.value" :label="opt.label" :value="opt.value" />
          </el-select>
        </el-form-item>
        <el-form-item label="所属部门" required>
          <el-select v-model="form.departmentId" :disabled="isSelf" style="width: 100%">
            <el-option v-for="d in departments" :key="d.id" :label="d.name" :value="d.id" />
          </el-select>
        </el-form-item>
        <el-form-item v-if="editingId === null" label="初始密码" required>
          <el-input v-model="form.password" type="password" show-password maxlength="50" placeholder="6~50 位初始登录密码" autocomplete="new-password" />
        </el-form-item>
        <el-form-item v-else label="启用状态">
          <el-switch v-model="form.isActive" :disabled="isSelf" active-text="启用" inactive-text="停用" />
        </el-form-item>
      </el-form>

      <template #footer>
        <el-button :disabled="saving" @click="dialogVisible = false">取消</el-button>
        <el-button type="primary" :loading="saving" @click="handleSave">保存</el-button>
      </template>
    </el-dialog>

    <el-dialog v-model="resetVisible" title="重置登录密码" width="440px" :close-on-click-modal="false">
      <div class="reset-target">
        目标用户：<b>{{ resetTarget?.realName }}</b>（{{ resetTarget?.username }}）
      </div>
      <el-alert
        title="重置后该用户下次登录需使用新密码，请通过安全渠道告知本人。"
        type="info"
        :closable="false"
        show-icon
        style="margin-bottom: 14px"
      />
      <el-form :label-position="isMobile ? 'top' : 'right'" :label-width="isMobile ? 'auto' : '95px'">
        <el-form-item label="新密码" required>
          <el-input v-model="resetForm.newPassword" type="password" show-password maxlength="50" placeholder="6~50 位新密码" autocomplete="new-password" />
        </el-form-item>
        <el-form-item label="确认新密码" required>
          <el-input v-model="resetForm.confirmPassword" type="password" show-password maxlength="50" placeholder="再次输入新密码" autocomplete="new-password" />
        </el-form-item>
      </el-form>
      <template #footer>
        <el-button :disabled="resetSaving" @click="resetVisible = false">取消</el-button>
        <el-button type="warning" :loading="resetSaving" @click="handleReset">确认重置</el-button>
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

.toolbar-right {
  display: flex;
  align-items: center;
  gap: 10px;
  flex-wrap: wrap;
}

.filter-keyword {
  width: 180px;
}

.filter-role {
  width: 140px;
}

.reset-target {
  margin-bottom: 12px;
  font-size: 14px;
  color: #303133;
}

.pagination-bar {
  display: flex;
  justify-content: center;
  margin-top: 16px;
}

@media (max-width: 768px) {
  .toolbar-right {
    width: 100%;
  }

  .toolbar-right .filter-keyword,
  .toolbar-right .filter-role {
    flex: 1 1 100%;
    width: 100%;
  }

  .toolbar-right .el-button {
    flex: 1;
  }
}
</style>
