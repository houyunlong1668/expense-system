import { computed, ref, watch, type Ref } from 'vue'

/** 轻量前端分页：列表接口仍一次返回全量，超过一页时在界面分页展示 */
export function usePagination<T>(source: Ref<readonly T[]>, pageSize = 10) {
  const page = ref(1)
  const total = computed(() => source.value.length)
  const paged = computed(() => {
    const start = (page.value - 1) * pageSize
    return source.value.slice(start, start + pageSize)
  })

  watch(total, (count) => {
    const maxPage = Math.max(1, Math.ceil(count / pageSize))
    if (page.value > maxPage) page.value = maxPage
  })

  return { page, total, paged, pageSize }
}
