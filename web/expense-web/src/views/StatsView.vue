<script setup lang="ts">
import { nextTick, onBeforeUnmount, onMounted, ref, watch } from 'vue'
import * as echarts from 'echarts/core'
import { BarChart, LineChart, PieChart } from 'echarts/charts'
import { GridComponent, LegendComponent, TooltipComponent } from 'echarts/components'
import { CanvasRenderer } from 'echarts/renderers'
import request from '../utils/request'
import type { StatsOverview } from '../types/api'

// 按需注册图表与组件，避免把 ECharts 全量打包进统计页
echarts.use([BarChart, LineChart, PieChart, GridComponent, LegendComponent, TooltipComponent, CanvasRenderer])

const months = ref(6)
const overview = ref<StatsOverview | null>(null)
const loading = ref(false)

const trendEl = ref<HTMLDivElement | null>(null)
const deptEl = ref<HTMLDivElement | null>(null)
const pieEl = ref<HTMLDivElement | null>(null)

let trendChart: ReturnType<typeof echarts.init> | null = null
let deptChart: ReturnType<typeof echarts.init> | null = null
let pieChart: ReturnType<typeof echarts.init> | null = null

function formatMoney(value: number | string | null | undefined): string {
  return Number(value || 0).toLocaleString('zh-CN', { minimumFractionDigits: 2, maximumFractionDigits: 2 })
}

function monthLabel(month: string): string {
  return `${Number(month.slice(5, 7))}月`
}

async function loadData() {
  loading.value = true
  try {
    const res = await request.get('/stats/overview', { params: { months: months.value } })
    overview.value = (res.data as { data: StatsOverview }).data
    await nextTick()
    initCharts()
    renderCharts()
  } catch {
    // 错误已由拦截器提示
  } finally {
    loading.value = false
  }
}

function initCharts() {
  if (trendEl.value && !trendChart) trendChart = echarts.init(trendEl.value)
  if (deptEl.value && !deptChart) deptChart = echarts.init(deptEl.value)
  if (pieEl.value && !pieChart) pieChart = echarts.init(pieEl.value)
}

function renderCharts() {
  const data = overview.value
  if (!data) return

  if (trendChart) {
    trendChart.setOption({
      color: ['#409eff', '#67c23a'],
      tooltip: {
        trigger: 'axis',
        axisPointer: { type: 'shadow' },
        formatter: (params: any) => {
          const idx = Array.isArray(params) ? params[0]?.dataIndex ?? 0 : 0
          const p = data.monthlyTrend[idx]
          if (!p) return ''
          return `${p.month}<br/>报销金额：¥ ${formatMoney(p.amount)}<br/>税额合计：¥ ${formatMoney(p.taxAmount)}<br/>归档笔数：${p.claimCount} 笔`
        }
      },
      legend: { data: ['报销金额', '归档笔数'], top: 4 },
      grid: { left: 16, right: 16, bottom: 10, top: 46, containLabel: true },
      xAxis: {
        type: 'category',
        data: data.monthlyTrend.map((p) => monthLabel(p.month)),
        axisTick: { alignWithLabel: true }
      },
      yAxis: [
        { type: 'value', name: '金额（元）', axisLabel: { formatter: (v: number) => v >= 10000 ? `${(v / 10000).toFixed(1)}万` : `${v}` } },
        { type: 'value', name: '笔数', minInterval: 1, splitLine: { show: false } }
      ],
      series: [
        {
          name: '报销金额',
          type: 'line',
          smooth: true,
          symbolSize: 8,
          data: data.monthlyTrend.map((p) => Number(p.amount)),
          areaStyle: { color: 'rgba(64, 158, 255, 0.14)' },
          lineStyle: { width: 3 }
        },
        {
          name: '归档笔数',
          type: 'bar',
          yAxisIndex: 1,
          barMaxWidth: 26,
          data: data.monthlyTrend.map((p) => p.claimCount),
          itemStyle: { borderRadius: [4, 4, 0, 0], color: 'rgba(103, 194, 58, 0.65)' }
        }
      ]
    })
  }

  if (deptChart) {
    const ranking = [...data.departmentRanking].sort((a, b) => a.amount - b.amount)
    deptChart.setOption({
      color: ['#409eff'],
      tooltip: {
        trigger: 'axis',
        axisPointer: { type: 'shadow' },
        formatter: (params: any) => {
          const item = Array.isArray(params) ? params[0] : params
          const p = ranking[item?.dataIndex ?? 0]
          if (!p) return ''
          return `${p.departmentName}<br/>报销金额：¥ ${formatMoney(p.amount)}<br/>归档笔数：${p.claimCount} 笔`
        }
      },
      grid: { left: 12, right: 52, bottom: 8, top: 12, containLabel: true },
      xAxis: { type: 'value', splitLine: { lineStyle: { type: 'dashed' } } },
      yAxis: {
        type: 'category',
        data: ranking.map((r) => r.departmentName),
        axisTick: { show: false }
      },
      series: [
        {
          type: 'bar',
          data: ranking.map((r) => Number(r.amount)),
          barMaxWidth: 26,
          itemStyle: {
            borderRadius: [0, 6, 6, 0],
            color: new echarts.graphic.LinearGradient(0, 0, 1, 0, [
              { offset: 0, color: '#79bbff' },
              { offset: 1, color: '#409eff' }
            ])
          },
          label: {
            show: true,
            position: 'right',
            formatter: (p: any) => `¥${Number(p.value || 0).toLocaleString('zh-CN', { maximumFractionDigits: 0 })}`
          }
        }
      ]
    })
  }

  if (pieChart) {
    pieChart.setOption({
      color: ['#409eff', '#67c23a', '#e6a23c', '#f56c6c', '#909399', '#9b59b6', '#36cfc9', '#f78fb3'],
      tooltip: {
        trigger: 'item',
        formatter: (p: any) => `${p.name}<br/>报销金额：¥ ${formatMoney(p.value)}<br/>占比：${p.percent}%`
      },
      legend: { type: 'scroll', bottom: 0 },
      series: [
        {
          type: 'pie',
          radius: ['42%', '68%'],
          center: ['50%', '45%'],
          avoidLabelOverlap: true,
          itemStyle: { borderColor: '#fff', borderWidth: 2, borderRadius: 4 },
          label: { formatter: '{b}\n{d}%' },
          data: data.categoryShare.map((c) => ({ name: c.categoryName, value: Number(c.amount) }))
        }
      ]
    })
  }
}

function handleResize() {
  trendChart?.resize()
  deptChart?.resize()
  pieChart?.resize()
}

watch(months, () => {
  loadData()
})

onMounted(async () => {
  window.addEventListener('resize', handleResize)
  await loadData()
})

onBeforeUnmount(() => {
  window.removeEventListener('resize', handleResize)
  trendChart?.dispose()
  deptChart?.dispose()
  pieChart?.dispose()
  trendChart = null
  deptChart = null
  pieChart = null
})
</script>

<template>
  <div v-loading="loading">
    <el-alert
      v-if="overview && overview.totalClaimCount === 0"
      title="所选期间暂无已完成归档的报销单"
      description="统计口径为财务已确认打款归档（Completed）的单据，按归档时间所在自然月统计，科目占比按报销明细行聚合。完成一笔打款后这里会自动产生数据。"
      type="info"
      :closable="false"
      show-icon
      style="margin-bottom: 16px"
    />

    <el-card shadow="never" class="toolbar-card">
      <div class="toolbar">
        <div>
          <div class="page-heading">报销统计与分析</div>
          <div class="page-sub">
            统计口径：已完成打款归档单据 · 金额按归档时间归属自然月 · 科目占比按明细行聚合
            <span v-if="overview">（{{ overview.startMonth }} ~ {{ overview.endMonth }}）</span>
          </div>
        </div>
        <div class="toolbar-actions">
          <el-radio-group v-model="months">
            <el-radio-button :value="3">近 3 个月</el-radio-button>
            <el-radio-button :value="6">近 6 个月</el-radio-button>
            <el-radio-button :value="12">近 12 个月</el-radio-button>
          </el-radio-group>
          <el-button :loading="loading" @click="loadData">刷新</el-button>
        </div>
      </div>
    </el-card>

    <div class="summary-grid">
      <div class="summary-card card-blue">
        <div class="summary-label">已归档报销总额</div>
        <div class="summary-value">¥ {{ formatMoney(overview?.totalAmount) }}</div>
        <div class="summary-foot">近 {{ months }} 个月全部已完成单据</div>
      </div>
      <div class="summary-card card-green">
        <div class="summary-label">归档单据数</div>
        <div class="summary-value">{{ overview?.totalClaimCount ?? 0 }} <span class="unit">笔</span></div>
        <div class="summary-foot">已通过全部审批并确认打款</div>
      </div>
      <div class="summary-card card-orange">
        <div class="summary-label">单均报销金额</div>
        <div class="summary-value">¥ {{ formatMoney(overview?.averageAmount) }}</div>
        <div class="summary-foot">归档总额 / 归档笔数</div>
      </div>
      <div class="summary-card card-purple">
        <div class="summary-label">税额合计</div>
        <div class="summary-value">¥ {{ formatMoney(overview?.totalTaxAmount) }}</div>
        <div class="summary-foot">各单据明细税额合计之和</div>
      </div>
    </div>

    <el-card shadow="never" class="chart-card">
      <template #header>
        <div class="chart-header">
          <span>月度报销趋势</span>
          <span class="chart-tip">折线：报销金额（元） · 柱状：归档笔数</span>
        </div>
      </template>
      <div ref="trendEl" class="chart chart-trend"></div>
    </el-card>

    <div class="chart-grid">
      <el-card shadow="never" class="chart-card">
        <template #header>
          <div class="chart-header">
            <span>部门报销排行</span>
            <span class="chart-tip">按报销金额降序</span>
          </div>
        </template>
        <div ref="deptEl" class="chart chart-half"></div>
      </el-card>

      <el-card shadow="never" class="chart-card">
        <template #header>
          <div class="chart-header">
            <span>费用科目占比</span>
            <span class="chart-tip">按 ExpenseItems 明细行金额聚合</span>
          </div>
        </template>
        <div ref="pieEl" class="chart chart-half"></div>
      </el-card>
    </div>
  </div>
</template>

<style scoped>
.toolbar-card {
  margin-bottom: 16px;
  border-radius: 8px;
}

.toolbar {
  display: flex;
  justify-content: space-between;
  align-items: center;
  gap: 16px;
  flex-wrap: wrap;
}

.page-heading {
  font-size: 17px;
  font-weight: 600;
  color: #303133;
  margin-bottom: 6px;
}

.page-sub {
  font-size: 13px;
  color: #909399;
  line-height: 1.5;
}

.toolbar-actions {
  display: flex;
  align-items: center;
  gap: 10px;
  flex-wrap: wrap;
}

.summary-grid {
  display: grid;
  grid-template-columns: repeat(4, minmax(0, 1fr));
  gap: 16px;
  margin-bottom: 16px;
}

@media (max-width: 1100px) {
  .summary-grid {
    grid-template-columns: repeat(2, minmax(0, 1fr));
  }
}

.summary-card {
  background: #fff;
  border-radius: 8px;
  padding: 18px 20px;
  border-left: 4px solid #409eff;
  box-shadow: 0 1px 4px rgba(0, 0, 0, 0.05);
}

.card-blue { border-left-color: #409eff; }
.card-green { border-left-color: #67c23a; }
.card-orange { border-left-color: #e6a23c; }
.card-purple { border-left-color: #9b59b6; }

.summary-label {
  font-size: 13px;
  color: #909399;
  margin-bottom: 8px;
}

.summary-value {
  font-size: 23px;
  font-weight: 700;
  color: #303133;
  line-height: 1.35;
  word-break: break-all;
}

.unit {
  font-size: 13px;
  font-weight: 400;
  color: #909399;
}

.summary-foot {
  margin-top: 8px;
  font-size: 12px;
  color: #909399;
}

.chart-card {
  margin-bottom: 16px;
  border-radius: 8px;
}

.chart-header {
  display: flex;
  justify-content: space-between;
  align-items: center;
  gap: 8px;
  font-weight: 600;
  font-size: 15px;
}

.chart-tip {
  font-size: 12px;
  color: #909399;
  font-weight: 400;
}

.chart {
  width: 100%;
}

.chart-trend {
  height: 340px;
}

.chart-grid {
  display: grid;
  grid-template-columns: repeat(2, minmax(0, 1fr));
  gap: 16px;
}

@media (max-width: 1000px) {
  .chart-grid {
    grid-template-columns: 1fr;
  }
}

.chart-half {
  height: 320px;
}

@media (max-width: 520px) {
  .summary-grid {
    grid-template-columns: 1fr;
  }

  .toolbar-actions {
    width: 100%;
  }

  .toolbar-actions :deep(.el-radio-group) {
    display: flex;
    flex: 1 1 100%;
  }

  .toolbar-actions :deep(.el-radio-button) {
    flex: 1;
  }

  .toolbar-actions :deep(.el-radio-button__inner) {
    width: 100%;
  }

  .toolbar-actions .el-button {
    width: 100%;
  }

  .chart-trend,
  .chart-half {
    height: 280px;
  }
}
</style>
