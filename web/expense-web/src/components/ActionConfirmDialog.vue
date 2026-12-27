<script setup lang="ts">
import { computed, nextTick, ref, watch } from 'vue'

interface ActionSummaryItem {
  label: string
  value: string
  highlight?: boolean
}

const visible = defineModel<boolean>({ default: false })
const reason = defineModel<string>('reason', { default: '' })

const props = withDefaults(
  defineProps<{
    variant?: 'approve' | 'pay' | 'reject'
    title: string
    description?: string
    confirmText?: string
    cancelText?: string
    loading?: boolean
    confirmKeyword?: string
    keywordLabel?: string
    reasonRequired?: boolean
    reasonLabel?: string
    reasonPlaceholder?: string
    reasonMaxLength?: number
    noteLabel?: string
    note?: string
    summary?: ActionSummaryItem[]
    hint?: string
  }>(),
  {
    variant: 'approve',
    description: '',
    confirmText: '确认',
    cancelText: '取消',
    loading: false,
    confirmKeyword: '',
    keywordLabel: '',
    reasonRequired: false,
    reasonLabel: '原因',
    reasonPlaceholder: '请输入原因',
    reasonMaxLength: 500,
    noteLabel: '说明',
    note: '',
    summary: () => [],
    hint: '操作提交后将写入审批留痕，请确认无误'
  }
)

const emit = defineEmits<{ confirm: []; cancel: [] }>()

const keywordInput = ref('')
const keywordInputRef = ref<{ focus: () => void } | null>(null)
const reasonInputRef = ref<{ focus: () => void } | null>(null)

const iconName = computed(() => {
  if (props.variant === 'pay') return 'Wallet'
  if (props.variant === 'reject') return 'Warning'
  return 'CircleCheck'
})

const keywordMatched = computed(() => {
  if (!props.confirmKeyword) return true
  return keywordInput.value.trim() === props.confirmKeyword
})

const keywordState = computed<'none' | 'empty' | 'ok' | 'error'>(() => {
  if (!props.confirmKeyword) return 'none'
  const typed = keywordInput.value.trim()
  if (!typed) return 'empty'
  return typed === props.confirmKeyword ? 'ok' : 'error'
})

const reasonLength = computed(() => reason.value.trim().length)

const reasonValid = computed(() => {
  if (!props.reasonRequired) return true
  return reasonLength.value > 0 && reasonLength.value <= props.reasonMaxLength
})

const canConfirm = computed(() => keywordMatched.value && reasonValid.value)

const reasonHint = computed(() => {
  if (!props.reasonRequired) return ''
  if (reasonLength.value === 0) return '请填写原因后再确认'
  if (reasonLength.value > props.reasonMaxLength) return `不能超过 ${props.reasonMaxLength} 字`
  return '已填写'
})

watch(visible, async (open) => {
  if (!open) return
  keywordInput.value = ''
  reason.value = ''
  await nextTick()
  if (props.confirmKeyword) {
    keywordInputRef.value?.focus()
  } else if (props.reasonRequired) {
    reasonInputRef.value?.focus()
  }
})

function handleBeforeClose(done: () => void) {
  if (props.loading) return
  done()
}

function handleCancel() {
  if (props.loading) return
  visible.value = false
  emit('cancel')
}

function handleConfirm() {
  if (props.loading || !canConfirm.value) return
  emit('confirm')
}
</script>

<template>
  <el-dialog
    v-model="visible"
    :class="['action-confirm-dialog', `variant-${variant}`]"
    width="500px"
    align-center
    append-to-body
    :show-close="false"
    :close-on-click-modal="false"
    :close-on-press-escape="!loading"
    :before-close="handleBeforeClose"
  >
    <div class="acd-shell">
      <div class="acd-head">
        <div class="acd-icon" aria-hidden="true">
          <el-icon :size="22"><component :is="iconName" /></el-icon>
        </div>
        <div class="acd-head-text">
          <div class="acd-eyebrow">二次确认</div>
          <h3 class="acd-title">{{ title }}</h3>
          <p v-if="description" class="acd-desc">{{ description }}</p>
        </div>
      </div>

      <div class="acd-body">
        <div v-if="summary.length" class="acd-summary">
          <div v-for="item in summary" :key="item.label" class="acd-summary-row">
            <span class="acd-summary-label">{{ item.label }}</span>
            <span class="acd-summary-value" :class="{ 'is-highlight': item.highlight }">{{ item.value }}</span>
          </div>
        </div>

        <div v-if="note" class="acd-note">
          <span class="acd-note-label">{{ noteLabel }}</span>
          <p class="acd-note-text">{{ note }}</p>
        </div>

        <div v-if="confirmKeyword" class="acd-field">
          <label class="acd-label" for="acd-keyword-input">
            {{ keywordLabel || `请输入「${confirmKeyword}」以确认` }}
            <span class="acd-req">*</span>
          </label>
          <el-input
            id="acd-keyword-input"
            ref="keywordInputRef"
            v-model="keywordInput"
            size="large"
            :class="{ 'acd-mismatch': keywordState === 'error' }"
            :placeholder="`请输入“${confirmKeyword}”`"
            autocomplete="off"
            @keyup.enter="handleConfirm"
          />
          <div class="acd-match-line" :class="keywordState">
            <template v-if="keywordState === 'ok'">输入正确，可以确认</template>
            <template v-else-if="keywordState === 'error'">输入不一致，请输入“{{ confirmKeyword }}”</template>
            <template v-else>请输入与操作一致的关键词以完成二次确认</template>
          </div>
        </div>

        <div v-if="reasonRequired" class="acd-field">
          <label class="acd-label" for="acd-reason-input">
            {{ reasonLabel }}
            <span class="acd-req">*</span>
          </label>
          <el-input
            id="acd-reason-input"
            ref="reasonInputRef"
            v-model="reason"
            type="textarea"
            :rows="3"
            resize="none"
            :maxlength="reasonMaxLength"
            show-word-limit
            :placeholder="reasonPlaceholder"
          />
          <div class="acd-match-line" :class="reasonLength > 0 && reasonLength <= reasonMaxLength ? 'ok' : (reasonLength > reasonMaxLength ? 'error' : 'empty')">
            {{ reasonHint }}
          </div>
        </div>
      </div>

      <div class="acd-foot">
        <span class="acd-foot-hint">{{ hint }}</span>
        <div class="acd-actions">
          <el-button class="acd-cancel-btn" :disabled="loading" @click="handleCancel">{{ cancelText }}</el-button>
          <el-button
            class="acd-confirm-btn"
            :loading="loading"
            :disabled="!canConfirm || loading"
            @click="handleConfirm"
          >
            {{ confirmText }}
          </el-button>
        </div>
      </div>
    </div>
  </el-dialog>
</template>

<style>
.action-confirm-dialog {
  --acd-color: #15803d;
  --acd-soft: #ecfdf5;
  --acd-border: #bbf7d0;
  border-radius: 16px;
  padding: 0;
  overflow: hidden;
  border: 1px solid #e5eaf2;
  background: #ffffff;
  box-shadow: 0 24px 60px rgba(15, 23, 42, 0.22);
}

.action-confirm-dialog.variant-pay {
  --acd-color: #1d4ed8;
  --acd-soft: #eff6ff;
  --acd-border: #bfdbfe;
}

.action-confirm-dialog.variant-reject {
  --acd-color: #b91c1c;
  --acd-soft: #fef2f2;
  --acd-border: #fecaca;
}

.action-confirm-dialog .el-dialog__header {
  display: none;
}

.action-confirm-dialog .el-dialog__body {
  padding: 0;
}

.acd-shell {
  font-family: inherit;
}

.acd-head {
  display: flex;
  align-items: flex-start;
  gap: 14px;
  padding: 22px 24px 18px;
  background: linear-gradient(180deg, var(--acd-soft) 0%, #ffffff 100%);
  border-bottom: 1px solid var(--acd-border);
}

.acd-icon {
  display: flex;
  align-items: center;
  justify-content: center;
  width: 44px;
  height: 44px;
  border-radius: 12px;
  background: var(--acd-color);
  color: #ffffff;
  flex-shrink: 0;
  box-shadow: 0 6px 14px rgba(15, 23, 42, 0.14);
}

.acd-head-text {
  min-width: 0;
}

.acd-eyebrow {
  margin-bottom: 3px;
  color: var(--acd-color);
  font-size: 11px;
  font-weight: 700;
  letter-spacing: 1.6px;
}

.acd-title {
  margin: 0;
  color: #0f172a;
  font-size: 18px;
  font-weight: 700;
  line-height: 1.4;
}

.acd-desc {
  margin: 6px 0 0;
  color: #64748b;
  font-size: 13px;
  line-height: 1.65;
}

.acd-body {
  padding: 18px 24px 2px;
}

.acd-summary {
  padding: 6px 14px;
  border: 1px solid #e8eef6;
  border-radius: 10px;
  background: #f8fafc;
}

.acd-summary-row {
  display: flex;
  align-items: flex-start;
  justify-content: space-between;
  gap: 16px;
  padding: 7px 0;
  font-size: 13px;
  line-height: 1.55;
}

.acd-summary-row + .acd-summary-row {
  border-top: 1px dashed #e5ebf3;
}

.acd-summary-label {
  flex-shrink: 0;
  min-width: 68px;
  color: #64748b;
}

.acd-summary-value {
  min-width: 0;
  color: #1e293b;
  font-weight: 500;
  text-align: right;
  word-break: break-word;
}

.acd-summary-value.is-highlight {
  color: var(--acd-color);
  font-weight: 700;
  font-variant-numeric: tabular-nums;
}

.acd-note {
  margin-top: 12px;
  padding: 10px 12px;
  border-left: 3px solid var(--acd-color);
  border-radius: 0 8px 8px 0;
  background: #f8fafc;
}

.acd-note-label {
  display: block;
  margin-bottom: 3px;
  color: #64748b;
  font-size: 11.5px;
  font-weight: 600;
}

.acd-note-text {
  margin: 0;
  color: #334155;
  font-size: 13px;
  line-height: 1.65;
  white-space: pre-wrap;
  word-break: break-word;
}

.acd-field {
  margin-top: 14px;
}

.acd-label {
  display: block;
  margin-bottom: 6px;
  color: #334155;
  font-size: 13px;
  font-weight: 600;
  line-height: 1.45;
}

.acd-req {
  color: #dc2626;
}

.acd-shell .el-input__wrapper {
  min-height: 42px;
  border-radius: 8px;
  box-shadow: 0 0 0 1px #cbd5e1 inset;
  transition: box-shadow 0.16s ease;
}

.acd-shell .el-input__wrapper:hover {
  box-shadow: 0 0 0 1px #94a3b8 inset;
}

.acd-shell .el-input__wrapper.is-focus {
  box-shadow: 0 0 0 1.5px var(--acd-color) inset;
}

.acd-shell .acd-mismatch .el-input__wrapper {
  box-shadow: 0 0 0 1px #dc2626 inset;
}

.acd-shell .el-textarea__inner {
  border-radius: 8px;
  padding: 9px 11px;
  box-shadow: 0 0 0 1px #cbd5e1 inset;
  font-family: inherit;
  font-size: 13px;
  line-height: 1.65;
  transition: box-shadow 0.16s ease;
}

.acd-shell .el-textarea__inner:hover {
  box-shadow: 0 0 0 1px #94a3b8 inset;
}

.acd-shell .el-textarea__inner:focus {
  box-shadow: 0 0 0 1.5px var(--acd-color) inset;
}

.acd-match-line {
  margin-top: 6px;
  min-height: 17px;
  color: #64748b;
  font-size: 11.5px;
  line-height: 1.5;
}

.acd-match-line.ok {
  color: #15803d;
}

.acd-match-line.error {
  color: #dc2626;
}

.acd-foot {
  display: flex;
  align-items: center;
  justify-content: space-between;
  gap: 12px;
  margin-top: 16px;
  padding: 14px 24px 18px;
  border-top: 1px solid #eef2f7;
  flex-wrap: wrap;
}

.acd-foot-hint {
  flex: 1 1 170px;
  color: #64748b;
  font-size: 11.5px;
  line-height: 1.5;
}

.acd-actions {
  display: flex;
  align-items: center;
  gap: 10px;
  flex-shrink: 0;
}

.acd-actions .el-button {
  height: 38px;
  margin-left: 0;
  padding: 0 18px;
  border-radius: 8px;
  font-size: 13.5px;
  font-weight: 600;
}

.acd-cancel-btn {
  border-color: #cbd5e1;
  color: #475569;
  background: #ffffff;
}

.acd-cancel-btn:hover {
  border-color: #94a3b8;
  color: #0f172a;
  background: #f8fafc;
}

.acd-actions .acd-confirm-btn {
  min-width: 108px;
  border-color: var(--acd-color);
  background: var(--acd-color);
  color: #ffffff;
  box-shadow: 0 4px 12px rgba(15, 23, 42, 0.12);
}

.acd-actions .acd-confirm-btn:hover {
  border-color: var(--acd-color);
  background: var(--acd-color);
  color: #ffffff;
  filter: brightness(0.94);
}

.acd-actions .acd-confirm-btn.is-disabled,
.acd-actions .acd-confirm-btn.is-disabled:hover {
  border-color: #cbd5e1;
  background: #cbd5e1;
  color: #ffffff;
  box-shadow: none;
  filter: none;
}

@media (max-width: 520px) {
  .action-confirm-dialog {
    width: calc(100vw - 24px) !important;
    margin: 0 12px;
  }

  .acd-head {
    padding: 18px 18px 14px;
  }

  .acd-body {
    padding: 14px 18px 2px;
  }

  .acd-foot {
    padding: 12px 18px 16px;
    flex-direction: column;
    align-items: stretch;
  }

  .acd-foot-hint {
    order: 2;
    flex: none;
  }

  .acd-actions {
    order: 1;
    width: 100%;
  }

  .acd-actions .el-button {
    flex: 1;
  }
}

@media (prefers-reduced-motion: reduce) {
  .acd-shell .el-input__wrapper,
  .acd-shell .el-textarea__inner {
    transition: none;
  }
}
</style>
