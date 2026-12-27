<script setup lang="ts">
import { computed, onMounted, ref } from 'vue'
import { useRoute, useRouter } from 'vue-router'
import { ElMessage, ElMessageBox } from 'element-plus'
import ClaimForm from '../../components/ClaimForm.vue'
import request from '../../utils/request'
import { useUserStore } from '../../stores/user'
import type { ClaimDetail, ClaimFormPayload } from '../../types/api'

const route = useRoute()
const router = useRouter()
const userStore = useUserStore()
const claimId = Number(route.params.id)

const detail = ref<ClaimDetail | null>(null)
const loading = ref(true)
const saving = ref(false)
const loadError = ref('')

const isOwner = computed(() => !!detail.value && userStore.userInfo?.id === detail.value.userId)
const isEditable = computed(
  () =>
    isOwner.value
    && !!detail.value
    && ['Draft', 'Rejected', 'Withdrawn'].includes(detail.value.status)
)

async function loadDetail() {
  loading.value = true
  loadError.value = ''
  try {
    const res = await request.get(`/claims/${claimId}`)
    detail.value = (res.data as { data: ClaimDetail }).data
  } catch (err) {
    detail.value = null
    const msg = (err as { response?: { data?: { message?: string } } })?.response?.data?.message
    loadError.value = msg || '加载报销单失败'
  } finally {
    loading.value = false
  }
}

async function handleSubmit(payload: ClaimFormPayload) {
  if (!detail.value) return
  saving.value = true
  try {
    await request.put(`/claims/${claimId}`, {
      ...payload,
      version: detail.value.version
    })
    ElMessage.success('报销单修改成功')
    router.push(`/claims/detail/${claimId}`)
  } catch (err) {
    const status = (err as { response?: { status?: number } })?.response?.status
    if (status === 409) {
      try {
        await ElMessageBox.confirm('页面上的数据已不是最新版本，是否重新加载最新内容？（当前未保存的修改将丢失）', '数据已更新', {
          type: 'warning',
          confirmButtonText: '重新加载',
          cancelButtonText: '留在当前页'
        })
        await loadDetail()
      } catch {
        // 用户选择留在当前页
      }
    }
  } finally {
    saving.value = false
  }
}

onMounted(loadDetail)
</script>

<template>
  <div v-loading="loading">
    <template v-if="detail && isEditable">
      <div style="margin-bottom: 12px; font-size: 16px; font-weight: 600">
        修改报销单（单号：{{ detail.claimNo }}，版本 {{ detail.version }}）
      </div>
      <ClaimForm
        :key="detail.version"
        mode="edit"
        :initial-data="detail"
        :submitting="saving"
        @submit="handleSubmit"
        @cancel="router.push(`/claims/detail/${claimId}`)"
      />
    </template>

    <el-card v-else-if="detail && !isEditable">
      <el-alert
        v-if="!isOwner"
        type="warning"
        title="仅申请人本人可以修改报销单"
        description="您当前只能查看该单据，如需调整内容请联系申请人操作。"
        :closable="false"
        show-icon
      />
      <el-alert
        v-else
        type="warning"
        :title="`当前单据状态为「${detail.statusLabel}」，不允许修改明细`"
        description="仅草稿、已驳回、已撤回状态的单据可以修改。"
        :closable="false"
        show-icon
      />
      <div style="margin-top: 16px">
        <el-button type="primary" @click="router.push(`/claims/detail/${claimId}`)">查看报销详情</el-button>
        <el-button @click="router.push('/claims/my')">返回我的报销</el-button>
      </div>
    </el-card>

    <el-card v-else-if="!loading">
      <el-result icon="error" title="无法加载报销单" :sub-title="loadError || '单据不存在或无权访问'">
        <template #extra>
          <el-button type="primary" @click="router.push('/claims/my')">返回我的报销</el-button>
        </template>
      </el-result>
    </el-card>
  </div>
</template>
