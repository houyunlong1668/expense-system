import axios from 'axios'
import { ElMessage } from 'element-plus'
import type { ApiResult } from '../types/api'

const TOKEN_KEY = 'expense_token'

export function getToken(): string {
  return localStorage.getItem(TOKEN_KEY) || ''
}

export function setToken(token: string) {
  localStorage.setItem(TOKEN_KEY, token)
}

export function clearToken() {
  localStorage.removeItem(TOKEN_KEY)
}

const request = axios.create({
  baseURL: '/api',
  timeout: 15000
})

request.interceptors.request.use((config) => {
  const token = getToken()
  if (token) {
    config.headers.Authorization = `Bearer ${token}`
  }
  return config
})

request.interceptors.response.use(
  (response) => {
    const body = response.data as ApiResult<unknown>
    // 文件流等非统一包装响应直接放行
    if (body && typeof body.code === 'number') {
      if (body.code === 200) {
        return response
      }
      ElMessage.error(body.message || '操作失败')
      return Promise.reject(new Error(body.message))
    }
    return response
  },
  (error) => {
    if (error.response?.status === 401) {
      const isLoginApi = error.config?.url?.includes('/auth/login')
      if (!isLoginApi) {
        clearToken()
        if (window.location.pathname !== '/login') {
          window.location.href = '/login'
        }
      }
      ElMessage.error(error.response?.data?.message || (isLoginApi ? '用户名或密码错误' : '登录状态已过期，请重新登录'))
    } else if (error.response?.status === 403) {
      ElMessage.error(error.response?.data?.message || '当前账号没有权限执行此操作')
    } else {
      ElMessage.error(error.response?.data?.message || '网络异常，请确认后端服务已启动')
    }
    return Promise.reject(error)
  }
)

export default request
