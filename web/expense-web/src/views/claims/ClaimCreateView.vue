<script setup lang="ts">
import { ref } from 'vue'
import { useRouter } from 'vue-router'
import { ElMessage } from 'element-plus'
import ClaimForm from '../../components/ClaimForm.vue'
import request from '../../utils/request'
import type { ClaimDetail, ClaimFormPayload } from '../../types/api'

const router = useRouter()
const saving = ref(false)

async function handleSubmit(payload: ClaimFormPayload, attachments: File[] = []) {
  if (saving.value) return
  saving.value = true
  try {
    // 第一步：先创建草稿，拿到单据 Id 与版本号
    const res = await request.post('/claims/draft', payload)
    const created = (res.data as { data: ClaimDetail }).data
    let version = created.version
    let uploadedCount = 0
    let failedCount = 0

    // 第二步：按顺序上传新建页选择的发票附件；每次上传成功后版本号递增 1
    for (const file of attachments) {
      const formData = new FormData()
      formData.append('file', file)
      formData.append('version', String(version))
      try {
        await request.post(`/claims/${created.id}/attachments`, formData)
        version += 1
        uploadedCount += 1
      } catch {
        failedCount += 1
      }
    }

    if (failedCount > 0) {
      // 草稿已经落库，避免用户重复点击造成多张草稿；进入详情页补传失败附件
      ElMessage.warning({
        message: `草稿已保存（单号 ${created.claimNo}），有 ${failedCount} 个发票附件上传失败，请进入详情页补传`,
        duration: 5000
      })
      router.push(`/claims/detail/${created.id}`)
      return
    }

    ElMessage.success(
      uploadedCount > 0
        ? `报销草稿及 ${uploadedCount} 个发票附件已保存（单号 ${created.claimNo}）`
        : `报销草稿已保存（单号 ${created.claimNo}）`
    )
    router.push('/claims/my')
  } catch {
    // 创建草稿失败，提示已由拦截器处理，保留当前填写内容
  } finally {
    saving.value = false
  }
}
</script>

<template>
  <div class="create-header">
    <span class="create-title">新建报销单（草稿）</span>
    <span class="create-tip">发票占用强查重与预算校验在「提交审批」时执行</span>
  </div>
  <ClaimForm mode="create" :submitting="saving" @submit="handleSubmit" @cancel="router.push('/claims/my')" />
</template>

<style scoped>
.create-header {
  display: flex;
  align-items: center;
  justify-content: space-between;
  flex-wrap: wrap;
  gap: 4px 12px;
  margin-bottom: 12px;
}

.create-title {
  font-size: 16px;
  font-weight: 600;
  color: #0f172a;
}

.create-tip {
  font-size: 12px;
  line-height: 1.5;
  color: #909399;
}
</style>
