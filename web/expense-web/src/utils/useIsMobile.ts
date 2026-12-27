import { onMounted, onUnmounted, ref } from 'vue'

/**
 * 响应式判断当前是否为窄屏/紧凑布局（默认 992px，与 MainLayout 侧边抽屉断点保持一致）。
 * 窄屏下各页面用卡片列表替代宽表格，避免 768~992px 平板竖屏仍显示桌面宽表格。
 */
export function useIsMobile(breakpoint = 992) {
  const isMobile = ref(window.innerWidth <= breakpoint)

  function update() {
    isMobile.value = window.innerWidth <= breakpoint
  }

  onMounted(() => {
    update()
    window.addEventListener('resize', update, { passive: true })
  })

  onUnmounted(() => {
    window.removeEventListener('resize', update)
  })

  return isMobile
}
