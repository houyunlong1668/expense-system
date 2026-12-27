<script setup lang="ts">
import { onMounted, ref } from 'vue'
import { ElMessage } from 'element-plus'
import request from '../../utils/request'
import { formatTaxRate } from '../../utils/format'
import { useIsMobile } from '../../utils/useIsMobile'
import type { AdminCategory, CreateCategoryPayload, UpdateCategoryPayload } from '../../types/api'

const isMobile = useIsMobile()
const categories = ref<AdminCategory[]>([])
const loading = ref(false)

async function loadData() {
  loading.value = true
  try {
    const res = await request.get('/admin/categories')
    categories.value = (res.data as { data: AdminCategory[] }).data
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
  code: string
  name: string
  taxRatePercent: number
  sortOrder: number
  isEnabled: boolean
}>({
  code: '',
  name: '',
  taxRatePercent: 6,
  sortOrder: 0,
  isEnabled: true
})

function openCreate() {
  editingId.value = null
  const maxSort = categories.value.reduce((max, c) => Math.max(max, c.sortOrder), 0)
  form.value = {
    code: '',
    name: '',
    taxRatePercent: 6,
    sortOrder: maxSort + 1,
    isEnabled: true
  }
  dialogVisible.value = true
}

function openEdit(row: AdminCategory) {
  editingId.value = row.id
  form.value = {
    code: row.code,
    name: row.name,
    taxRatePercent: Number((Number(row.defaultTaxRate) * 100).toFixed(2)),
    sortOrder: row.sortOrder,
    isEnabled: row.isEnabled
  }
  dialogVisible.value = true
}

async function handleSave() {
  const code = form.value.code.trim().toUpperCase()
  const name = form.value.name.trim()
  if (editingId.value === null && !/^[A-Z0-9_]{2,20}$/.test(code)) {
    ElMessage.warning('科目编码需为 2~20 位大写字母、数字或下划线')
    return
  }
  if (!name) {
    ElMessage.warning('请填写科目名称')
    return
  }
  const percent = Number(form.value.taxRatePercent)
  if (Number.isNaN(percent) || percent < 0 || percent > 100) {
    ElMessage.warning('默认税率必须在 0% ~ 100% 之间')
    return
  }

  const rate = Number((percent / 100).toFixed(4))
  saving.value = true
  try {
    if (editingId.value === null) {
      const payload: CreateCategoryPayload = {
        code,
        name,
        defaultTaxRate: rate,
        sortOrder: Number(form.value.sortOrder),
        isEnabled: form.value.isEnabled
      }
      await request.post('/admin/categories', payload)
      ElMessage.success(`费用科目 ${payload.code} 已创建`)
    } else {
      const payload: UpdateCategoryPayload = {
        name,
        defaultTaxRate: rate,
        sortOrder: Number(form.value.sortOrder),
        isEnabled: form.value.isEnabled
      }
      await request.put(`/admin/categories/${editingId.value}`, payload)
      ElMessage.success('费用科目已保存')
    }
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
      title="费用科目字典说明"
      description="科目编码创建后不可修改；停用后新建/修改报销单时不可再选择该科目，历史单据与统计报表仍可正常展示。默认税率用于新建报销明细行时的初始税率。"
      type="info"
      :closable="false"
      show-icon
      style="margin-bottom: 16px"
    />

    <el-card shadow="never">
      <div class="table-head">
        <div>
          <div class="table-title">费用科目（共 {{ categories.length }} 个）</div>
          <div class="table-sub">排序号越小在报销下拉列表中越靠前</div>
        </div>
        <el-button type="primary" @click="openCreate">新增费用科目</el-button>
      </div>

      <!-- 手机/窄屏：卡片列表 -->
      <div v-if="isMobile" v-loading="loading" class="mobile-card-list">
        <el-empty v-if="!loading && categories.length === 0" :image-size="70" description="暂无费用科目" />
        <article v-for="row in categories" :key="row.id" class="mobile-card">
          <div class="mobile-card-head">
            <div class="mobile-card-title">{{ row.name }}</div>
            <el-tag :type="row.isEnabled ? 'success' : 'info'" size="small">{{ row.isEnabled ? '启用' : '停用' }}</el-tag>
          </div>

          <div class="mobile-card-rows">
            <div class="mobile-card-row">
              <span>科目编码</span>
              <span><el-tag effect="plain" size="small">{{ row.code }}</el-tag></span>
            </div>
            <div class="mobile-card-row">
              <span>默认税率</span>
              <span>{{ formatTaxRate(Number(row.defaultTaxRate)) }}</span>
            </div>
            <div class="mobile-card-row">
              <span>排序号</span>
              <span>{{ row.sortOrder }}</span>
            </div>
          </div>

          <div class="mobile-card-actions">
            <el-button type="primary" plain size="small" @click="openEdit(row)">编辑</el-button>
          </div>
        </article>
      </div>

      <!-- 桌面端：表格视图 -->
      <el-table v-else :data="categories" v-loading="loading" border stripe>
        <el-table-column prop="sortOrder" label="排序" width="80" align="center" />
        <el-table-column label="科目编码" width="150">
          <template #default="{ row }">
            <el-tag effect="plain" size="small">{{ row.code }}</el-tag>
          </template>
        </el-table-column>
        <el-table-column prop="name" label="科目名称" min-width="160" />
        <el-table-column label="默认税率" width="130" align="right">
          <template #default="{ row }">
            {{ formatTaxRate(Number(row.defaultTaxRate)) }}
          </template>
        </el-table-column>
        <el-table-column label="状态" width="100" align="center">
          <template #default="{ row }">
            <el-tag :type="row.isEnabled ? 'success' : 'info'" size="small">{{ row.isEnabled ? '启用' : '停用' }}</el-tag>
          </template>
        </el-table-column>
        <el-table-column label="操作" width="100" align="center" fixed="right">
          <template #default="{ row }">
            <el-button type="primary" link @click="openEdit(row)">编辑</el-button>
          </template>
        </el-table-column>

        <template #empty>
          <el-empty description="暂无费用科目" />
        </template>
      </el-table>
    </el-card>

    <el-dialog
      v-model="dialogVisible"
      :title="editingId === null ? '新增费用科目' : '编辑费用科目'"
      width="480px"
      :close-on-click-modal="false"
    >
      <el-form :label-position="isMobile ? 'top' : 'right'" :label-width="isMobile ? 'auto' : '105px'">
        <el-form-item label="科目编码" required>
          <el-input
            v-model="form.code"
            :disabled="editingId !== null"
            maxlength="20"
            placeholder="例如：TRAVEL（创建后不可修改）"
            @input="form.code = form.code.toUpperCase()"
          />
        </el-form-item>
        <el-form-item label="科目名称" required>
          <el-input v-model="form.name" maxlength="50" placeholder="例如：差旅费" />
        </el-form-item>
        <el-form-item label="默认税率（%）" required>
          <el-input-number
            v-model="form.taxRatePercent"
            :min="0"
            :max="100"
            :precision="2"
            :step="1"
            controls-position="right"
            style="width: 180px"
          />
          <span class="percent-unit">%</span>
          <div class="form-hint">例如增值税率 13% 在这里填 13，后端按 0.13 保存</div>
        </el-form-item>
        <el-form-item label="排序号" required>
          <el-input-number v-model="form.sortOrder" :min="0" :max="9999" :step="1" controls-position="right" />
          <span class="form-hint" style="margin-left: 10px">数值越小越靠前</span>
        </el-form-item>
        <el-form-item label="启用状态">
          <el-switch v-model="form.isEnabled" active-text="启用" inactive-text="停用" />
          <div v-if="editingId !== null && !form.isEnabled" class="form-hint">
            停用后新建报销不可选择本科目，历史单据与报表不受影响
          </div>
        </el-form-item>
      </el-form>

      <template #footer>
        <el-button :disabled="saving" @click="dialogVisible = false">取消</el-button>
        <el-button type="primary" :loading="saving" @click="handleSave">保存</el-button>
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

.percent-unit {
  margin-left: 8px;
  color: #606266;
}

.form-hint {
  width: 100%;
  font-size: 12px;
  color: #909399;
  line-height: 1.5;
  margin-top: 4px;
}

@media (max-width: 520px) {
  .table-head .el-button {
    width: 100%;
  }
}
</style>
