import { defineStore } from 'pinia'
import request, { clearToken, getToken, setToken } from '../utils/request'
import type { LoginResponse, UserInfo } from '../types/api'

export const useUserStore = defineStore('user', {
  state: () => ({
    token: getToken(),
    userInfo: null as UserInfo | null
  }),
  actions: {
    async login(username: string, password: string) {
      const res = await request.post('/auth/login', { username, password })
      const data = (res.data as { data: LoginResponse }).data
      this.token = data.token
      this.userInfo = data.user
      setToken(data.token)
    },
    async fetchMe() {
      const res = await request.get('/auth/me')
      this.userInfo = (res.data as { data: UserInfo }).data
    },
    logout() {
      this.token = ''
      this.userInfo = null
      clearToken()
    }
  }
})
