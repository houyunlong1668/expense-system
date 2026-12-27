<script setup lang="ts">
import { claimStatusTagType, formatDateTime } from '../utils/format'
import type { ClaimSummary } from '../types/api'

withDefaults(
  defineProps<{
    claim: ClaimSummary
    showStatus?: boolean
    showApplicant?: boolean
    timeField?: 'submittedAt' | 'createdAt' | 'none'
    progressText?: string
  }>(),
  {
    showStatus: true,
    showApplicant: true,
    timeField: 'submittedAt'
  }
)
</script>

<template>
  <article class="mobile-card">
    <div class="mobile-card-head">
      <div class="mobile-card-title">{{ claim.title }}</div>
      <el-tag v-if="showStatus" :type="claimStatusTagType(claim.status)" size="small" effect="plain">
        {{ claim.statusLabel }}
      </el-tag>
    </div>

    <div class="mobile-card-amount-row">
      <span class="mobile-card-amount-label">报销总额</span>
      <span class="mobile-card-amount">¥ {{ Number(claim.totalAmount).toFixed(2) }}</span>
    </div>

    <div class="mobile-card-rows">
      <div class="mobile-card-row">
        <span>报销单号</span>
        <span>{{ claim.claimNo }}</span>
      </div>
      <div v-if="showApplicant" class="mobile-card-row">
        <span>申请人</span>
        <span>{{ claim.applicantName }} · {{ claim.departmentName }}</span>
      </div>
      <div class="mobile-card-row">
        <span>费用科目</span>
        <span>{{ claim.categoryName }} · {{ claim.itemCount }} 张发票</span>
      </div>
      <div class="mobile-card-row">
        <span>当前进度</span>
        <span>{{ progressText || `第 ${claim.currentRound} 轮 · 第 ${claim.currentStep} 级` }}</span>
      </div>
      <div v-if="timeField !== 'none'" class="mobile-card-row">
        <span>{{ timeField === 'submittedAt' ? '提交时间' : '创建时间' }}</span>
        <span>{{ formatDateTime(timeField === 'submittedAt' ? claim.submittedAt || claim.createdAt : claim.createdAt) }}</span>
      </div>
    </div>

    <div v-if="$slots.actions" class="mobile-card-actions">
      <slot name="actions" />
    </div>
  </article>
</template>
