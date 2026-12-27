<script setup lang="ts">
import { reactive, ref } from 'vue'
import { useRoute, useRouter } from 'vue-router'
import { ElMessage } from 'element-plus'
import { useUserStore } from '../stores/user'

const router = useRouter()
const route = useRoute()
const userStore = useUserStore()

const form = reactive({ username: 'employee', password: '123456' })
const loading = ref(false)

const demoAccounts = [
  { role: '员工', name: '李小明', username: 'employee' },
  { role: '部门主管', name: '孙经理', username: 'manager' },
  { role: '研发副主管', name: '李经理', username: 'manager2' },
  { role: '财务', name: '钱会计', username: 'finance' },
  { role: '分管领导', name: '赵总', username: 'leader' },
  { role: '管理端', name: '系统管理员', username: 'admin' }
]

const flowSteps = ['提交申请', '多级审批', '财务打款', '事后稽核']

function fillAccount(username: string) {
  form.username = username
  form.password = '123456'
}

async function submit() {
  if (!form.username.trim() || !form.password) {
    ElMessage.warning('请输入用户名和密码')
    return
  }
  loading.value = true
  try {
    await userStore.login(form.username.trim(), form.password)
    ElMessage.success(`欢迎，${userStore.userInfo?.realName}`)
    const redirect = (route.query.redirect as string) || '/dashboard'
    router.push(redirect)
  } catch {
    // 错误提示已由 axios 拦截器统一弹出
  } finally {
    loading.value = false
  }
}
</script>

<template>
  <div class="login-page">
    <!-- 左侧墨黑品牌区：纯色、大字、朱红强调 -->
    <aside class="brand-panel">
      <div class="brand-top">
        <div class="brand-mark" aria-hidden="true">
          <el-icon :size="21"><Wallet /></el-icon>
        </div>
        <div class="brand-name">
          <span class="brand-name-cn">财务报销管理系统</span>
          <span class="brand-name-en">EXPENSE REIMBURSEMENT</span>
        </div>
      </div>

      <div class="brand-main">
        <div class="brand-kicker">企业费用管理</div>
        <h1 class="brand-heading">
          每一笔费用，<br />
          都<span class="brand-heading-accent">清清楚楚</span>。
        </h1>
        <p class="brand-desc">
          从报销申请、多级审批、财务打款到事后稽核，全流程线上办理、全程留痕，让费用管理简单、规范、可追溯。
        </p>
      </div>

      <div class="brand-flow" aria-label="报销业务流程">
        <div v-for="(step, index) in flowSteps" :key="step" class="flow-step">
          <span class="flow-num">0{{ index + 1 }}</span>
          <span class="flow-name">{{ step }}</span>
        </div>
      </div>
    </aside>

    <!-- 右侧暖白登录区 -->
    <main class="form-panel">
      <div class="mobile-brand">
        <div class="brand-mark" aria-hidden="true">
          <el-icon :size="19"><Wallet /></el-icon>
        </div>
        <div class="brand-name">
          <span class="mobile-brand-title">财务报销管理系统</span>
          <span class="mobile-brand-sub">企业费用管理</span>
        </div>
      </div>

      <div class="form-inner">
        <div class="form-heading">
          <div class="form-kicker">账号登录</div>
          <h2 class="form-title">欢迎登录</h2>
          <p class="form-desc">使用系统账号进入财务报销管理平台</p>
        </div>

        <el-form :model="form" label-position="top" class="login-form" @keyup.enter="submit">
          <el-form-item label="用户名">
            <el-input
              v-model="form.username"
              placeholder="请输入用户名"
              size="large"
              clearable
              autocomplete="username"
              aria-label="用户名"
            />
          </el-form-item>
          <el-form-item label="密码">
            <el-input
              v-model="form.password"
              type="password"
              placeholder="请输入密码"
              size="large"
              show-password
              autocomplete="current-password"
              aria-label="密码"
            />
          </el-form-item>
          <el-button type="primary" size="large" class="login-submit" :loading="loading" @click="submit">
            登录系统
          </el-button>
        </el-form>

        <section class="demo-section" aria-label="演示账号">
          <div class="demo-head">
            <div class="demo-head-left">
              <span class="demo-title">演示账号</span>
              <span class="demo-hint">点击填入</span>
            </div>
            <span class="demo-pass">统一密码 <code>123456</code></span>
          </div>
          <div class="demo-grid">
            <button
              v-for="acc in demoAccounts"
              :key="acc.username"
              type="button"
              class="demo-account"
              :class="{ active: form.username === acc.username }"
              :aria-pressed="form.username === acc.username"
              @click="fillAccount(acc.username)"
            >
              <span class="demo-role">{{ acc.role }}</span>
              <span class="demo-name">{{ acc.name }}</span>
            </button>
          </div>
        </section>

        <div class="form-footnote">仅限授权人员使用 · 操作全程留痕</div>
      </div>
    </main>
  </div>
</template>

<style scoped>
.login-page {
  --paper: #f5f7fb;
  --paper-deep: #e8eef7;
  --ink: #0f172a;
  --ink-soft: #64748b;
  --accent: #1d4ed8;
  --accent-dark: #1e40af;
  --accent-bright: #93c5fd;
  --accent-soft: #dbeafe;
  --line: #cbd5e1;
  --navy: #0f2d52;

  --el-color-primary: #1d4ed8;
  --el-color-primary-light-3: #4b7bea;
  --el-color-primary-light-5: #7fa1f1;
  --el-color-primary-light-7: #b3c8f8;
  --el-color-primary-light-8: #cbd9fa;
  --el-color-primary-light-9: #eff6ff;
  --el-color-primary-dark-2: #1e40af;

  display: grid;
  grid-template-columns: minmax(0, 1.08fr) minmax(450px, 0.92fr);
  min-height: 100vh;
  min-height: 100dvh;
  background: var(--paper);
  color-scheme: light;
}

/* ---------- 左侧品牌区 ---------- */
.brand-panel {
  position: relative;
  display: flex;
  flex-direction: column;
  justify-content: space-between;
  gap: 40px;
  padding: 44px clamp(36px, 4.8vw, 76px) 40px;
  background: var(--navy);
  color: #f8fafc;
  border-right: 6px solid #3b82f6;
}

.brand-top {
  display: flex;
  align-items: center;
  gap: 12px;
}

.brand-mark {
  display: flex;
  align-items: center;
  justify-content: center;
  width: 40px;
  height: 40px;
  border-radius: 8px;
  background: #ffffff;
  color: var(--accent);
  flex-shrink: 0;
}

.brand-name {
  display: flex;
  flex-direction: column;
  gap: 2px;
  min-width: 0;
}

.brand-name-cn {
  color: #ffffff;
  font-size: 16px;
  font-weight: 700;
  letter-spacing: 0.5px;
  line-height: 1.35;
}

.brand-name-en {
  color: rgba(219, 234, 254, 0.68);
  font-size: 10px;
  font-weight: 600;
  letter-spacing: 1.6px;
  line-height: 1.4;
}

.brand-main {
  max-width: 600px;
}

.brand-kicker {
  display: flex;
  align-items: center;
  gap: 10px;
  margin-bottom: 22px;
  color: #bfdbfe;
  font-size: 13px;
  font-weight: 700;
  letter-spacing: 2.4px;
}

.brand-kicker::before {
  content: '';
  width: 28px;
  height: 3px;
  background: #60a5fa;
}

.brand-heading {
  margin: 0;
  color: #ffffff;
  font-size: clamp(40px, 4.4vw, 66px);
  font-weight: 700;
  line-height: 1.16;
  letter-spacing: -1.2px;
}

.brand-heading-accent {
  color: #93c5fd;
}

.brand-desc {
  max-width: 480px;
  margin: 24px 0 0;
  color: rgba(226, 232, 240, 0.8);
  font-size: 14.5px;
  line-height: 1.9;
}

.brand-flow {
  display: grid;
  grid-template-columns: repeat(4, minmax(0, 1fr));
  gap: 16px;
  padding-top: 20px;
  border-top: 1px solid rgba(255, 255, 255, 0.18);
}

.flow-step {
  display: flex;
  align-items: baseline;
  gap: 8px;
  min-width: 0;
}

.flow-num {
  color: #93c5fd;
  font-size: 17px;
  font-weight: 800;
  line-height: 1;
  letter-spacing: 0.2px;
}

.flow-name {
  color: rgba(226, 232, 240, 0.85);
  font-size: 12.5px;
  line-height: 1.4;
  white-space: nowrap;
}

/* ---------- 右侧登录区 ---------- */
.form-panel {
  display: flex;
  flex-direction: column;
  align-items: center;
  justify-content: center;
  padding: 44px clamp(24px, 4.4vw, 64px);
  background: var(--paper);
}

.mobile-brand {
  display: none;
}

.form-inner {
  width: 100%;
  max-width: 390px;
}

.form-heading {
  margin-bottom: 26px;
}

.form-kicker {
  margin-bottom: 8px;
  color: var(--accent);
  font-size: 12px;
  font-weight: 700;
  letter-spacing: 2.2px;
}

.form-title {
  margin: 0;
  color: var(--ink);
  font-size: 34px;
  font-weight: 700;
  line-height: 1.25;
  letter-spacing: -0.4px;
}

.form-desc {
  margin: 10px 0 0;
  color: var(--ink-soft);
  font-size: 13.5px;
  line-height: 1.65;
}

.login-form :deep(.el-form-item) {
  margin-bottom: 18px;
}

.login-form :deep(.el-form-item__label) {
  margin-bottom: 6px;
  color: var(--ink);
  font-size: 13px;
  font-weight: 700;
  line-height: 1.4;
}

.login-form :deep(.el-input__wrapper) {
  min-height: 46px;
  padding: 1px 12px;
  border-radius: 6px;
  background: #ffffff;
  box-shadow: 0 0 0 1px var(--line) inset;
  transition: box-shadow 0.16s ease, background-color 0.16s ease;
}

.login-form :deep(.el-input__wrapper:hover) {
  box-shadow: 0 0 0 1px #94a3b8 inset;
}

.login-form :deep(.el-input__wrapper.is-focus) {
  background: #ffffff;
  box-shadow: 0 0 0 1.5px var(--accent) inset, 0 0 0 3px rgba(29, 78, 216, 0.14);
}

.login-form :deep(.el-input__inner) {
  color: var(--ink);
}

.login-submit {
  width: 100%;
  height: 48px;
  margin-top: 6px;
  border: none;
  border-radius: 6px;
  background: var(--accent);
  color: #ffffff;
  box-shadow: 0 6px 16px rgba(29, 78, 216, 0.22);
  font-size: 15px;
  font-weight: 600;
  letter-spacing: 2px;
  transition: background-color 0.16s ease, box-shadow 0.16s ease;
}

.login-submit:hover,
.login-submit:focus {
  background: var(--accent-dark);
  color: #ffffff;
  box-shadow: 0 8px 20px rgba(29, 78, 216, 0.28);
}

.login-submit:active {
  background: #1e3a8a;
  color: #ffffff;
}

/* ---------- 演示账号 ---------- */
.demo-section {
  margin-top: 30px;
  padding-top: 18px;
  border-top: 1px solid #dbe3ef;
}

.demo-head {
  display: flex;
  align-items: center;
  justify-content: space-between;
  flex-wrap: wrap;
  gap: 8px;
  margin-bottom: 12px;
}

.demo-head-left {
  display: flex;
  align-items: baseline;
  gap: 8px;
}

.demo-title {
  color: var(--ink);
  font-size: 14px;
  font-weight: 700;
}

.demo-hint {
  color: var(--ink-soft);
  font-size: 12px;
}

.demo-pass {
  color: var(--ink-soft);
  font-size: 12px;
  white-space: nowrap;
}

.demo-pass code {
  margin-left: 3px;
  padding: 2px 7px;
  border-radius: 4px;
  background: var(--accent);
  color: #ffffff;
  font-family: ui-monospace, Consolas, monospace;
  font-size: 12px;
  font-weight: 600;
  letter-spacing: 0.4px;
}

.demo-grid {
  display: grid;
  grid-template-columns: repeat(2, minmax(0, 1fr));
  gap: 8px;
}

.demo-account {
  display: flex;
  flex-direction: column;
  align-items: flex-start;
  justify-content: center;
  gap: 2px;
  min-width: 0;
  min-height: 52px;
  padding: 8px 11px;
  border: 1px solid var(--line);
  border-radius: 6px;
  background: #ffffff;
  font-family: inherit;
  text-align: left;
  cursor: pointer;
  transition: border-color 0.16s ease, background-color 0.16s ease, box-shadow 0.16s ease;
}

.demo-account:hover {
  border-color: var(--accent);
  box-shadow: 0 2px 8px rgba(29, 78, 216, 0.08);
}

.demo-account.active {
  border-color: var(--accent);
  background: var(--accent);
  box-shadow: 0 4px 12px rgba(29, 78, 216, 0.2);
}

.demo-role {
  max-width: 100%;
  overflow: hidden;
  text-overflow: ellipsis;
  white-space: nowrap;
  color: var(--ink-soft);
  font-size: 11.5px;
  line-height: 1.45;
}

.demo-name {
  max-width: 100%;
  overflow: hidden;
  text-overflow: ellipsis;
  white-space: nowrap;
  color: var(--ink);
  font-size: 13.5px;
  font-weight: 700;
  line-height: 1.45;
}

.demo-account.active .demo-role {
  color: #dbeafe;
}

.demo-account.active .demo-name {
  color: #ffffff;
}

.demo-account:focus-visible {
  outline: 2px solid var(--accent);
  outline-offset: 2px;
}

.form-footnote {
  margin-top: 22px;
  color: var(--ink-soft);
  font-size: 12px;
  line-height: 1.5;
  text-align: center;
}

/* ---------- 响应式适配 ---------- */
@media (max-width: 1180px) {
  .brand-panel {
    padding: 40px 40px 34px;
  }

  .brand-heading {
    font-size: 46px;
  }

  .brand-desc {
    font-size: 13.5px;
  }

  .flow-step {
    flex-direction: column;
    gap: 4px;
  }
}

@media (max-width: 920px) {
  .login-page {
    display: block;
    min-height: 100vh;
    min-height: 100dvh;
  }

  .brand-panel {
    display: none;
  }

  .form-panel {
    min-height: 100vh;
    min-height: 100dvh;
    align-items: stretch;
    justify-content: flex-start;
    padding: 20px 18px calc(20px + env(safe-area-inset-bottom, 0px));
  }

  .mobile-brand {
    display: flex;
    align-items: center;
    gap: 10px;
    width: 100%;
    max-width: 430px;
    margin: 0 auto 24px;
    padding: 0 2px;
    flex-shrink: 0;
  }

  .mobile-brand .brand-mark {
    width: 36px;
    height: 36px;
    background: var(--accent);
    color: #ffffff;
  }

  .mobile-brand-title {
    color: var(--ink);
    font-size: 16px;
    font-weight: 800;
    line-height: 1.35;
  }

  .mobile-brand-sub {
    color: var(--ink-soft);
    font-size: 11.5px;
    line-height: 1.45;
  }

  .form-inner {
    max-width: 430px;
    margin: 0 auto;
  }

  .form-heading {
    margin-bottom: 22px;
  }

  .form-title {
    font-size: 32px;
  }

  .demo-section {
    margin-top: 24px;
  }

  .form-footnote {
    margin-top: 18px;
    font-size: 11.5px;
  }
}

@media (max-width: 360px) {
  .form-panel {
    padding-left: 14px;
    padding-right: 14px;
  }

  .demo-head {
    align-items: flex-start;
    flex-direction: column;
    gap: 4px;
  }

  .demo-account {
    padding: 8px;
  }
}

@media (prefers-reduced-motion: reduce) {
  .login-form :deep(.el-input__wrapper),
  .login-submit,
  .demo-account {
    transition: none;
  }
}
</style>
