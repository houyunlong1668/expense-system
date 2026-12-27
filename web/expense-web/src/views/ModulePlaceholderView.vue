<script setup lang="ts">
import { computed } from 'vue'
import { useRoute } from 'vue-router'

const route = useRoute()
const stageText = computed(() => (route.meta.stage as string) || '功能模块开发中')
</script>

<template>
  <el-card>
    <el-empty :description="stageText">
      <template #image>
        <el-icon :size="64" color="#909399"><Setting /></el-icon>
      </template>
    </el-empty>
  </el-card>
</template>
