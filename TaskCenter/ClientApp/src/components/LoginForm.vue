<script setup lang="ts">
import { ref, computed, onMounted } from 'vue'
import { useRouter, useRoute } from 'vue-router'
import { useAuthStore } from '@/auth'

type State = 'idle' | 'submitting' | 'success' | 'error'

const router = useRouter()
const route = useRoute()
const auth = useAuthStore()

// 登入後欲返回的頁面（由 router 導向時帶上的 query）
const returnUrl = computed(() => {
  const raw = route.query.returnUrl
  return typeof raw === 'string' && raw.startsWith('/') ? raw : ''
})

const id = ref('')
const password = ref('')
const rememberMe = ref(false)
// 後端要求兩步驟驗證時才顯示驗證碼欄位
const requireTwoFactor = ref(false)
const codeDigit = ref('')
const state = ref<State>('idle')
const errorMsg = ref('')

// 基本驗證
const idError = computed(() => {
  if (!id.value.trim()) return '請輸入 ID'
  return ''
})
const passwordError = computed(() => {
  if (!password.value) return '請輸入密碼'
  if (password.value.length < 6) return '密碼至少 6 碼'
  return ''
})
const hasErrors = computed(() => !!idError.value || !!passwordError.value)
// If already logged in, redirect to the target (returnUrl) or main page
onMounted(() => {
  if (auth.isLoggedIn.value) {
    router.replace(returnUrl.value || '/MainPage')
  }
})

// 提交表單
const onSubmit = async () => {
  errorMsg.value = ''
  if (hasErrors.value) {
    state.value = 'error'
    return
  }
  try {
    state.value = 'submitting'
    const data = await auth.login(id.value.trim(), password.value, rememberMe.value, codeDigit.value.trim() || undefined)
    if (data?.success) {
      state.value = 'success'
      // Navigate within the SPA instead of a full page reload.
      // 優先返回登入前頁面（returnUrl），其次採用後端建議的 redirectUrl
      const target = returnUrl.value || data.redirectUrl || '/MainPage'
      router.push(target)
    } else {
      state.value = 'error'
      if (data?.requireTwoFactor) {
        requireTwoFactor.value = true
        codeDigit.value = ''
      }
      errorMsg.value = data?.message || '登入失敗，請確認帳密'
    }
  } catch (err: any) {
    state.value = 'error'
    errorMsg.value = err?.response?.data?.message || '系統發生錯誤，稍後再試'
  }
}
</script>

<template>
  <div class="container py-5">
    <div class="row justify-content-center">
      <div class="col-12 col-sm-10 col-md-6 col-lg-4">
        <div class="card shadow-sm">
          <div class="card-body">
            <h1 class="h4 mb-3 text-center">電子發票系統</h1>
            <form @submit.prevent="onSubmit" novalidate>
              <!-- ID -->
              <div class="mb-3">
                <label for="loginId" class="form-label">ID</label>
                <input
                  id="loginId"
                  type="text"
                  class="form-control"
                  :class="{ 'is-invalid': idError }"
                  v-model="id"
                  autocomplete="username"
                  placeholder="請輸入 ID"
                />
                <div class="invalid-feedback" v-if="idError">{{ idError }}</div>
              </div>

              <!-- Password -->
              <div class="mb-3">
                <label for="loginPassword" class="form-label">Password</label>
                <input
                  id="loginPassword"
                  type="password"
                  class="form-control"
                  :class="{ 'is-invalid': passwordError }"
                  v-model="password"
                  autocomplete="current-password"
                  placeholder="請輸入密碼"
                />
                <div class="invalid-feedback" v-if="passwordError">
                  {{ passwordError }}
                </div>
              </div>

              <!-- Two-factor code -->
              <div class="mb-3" v-if="requireTwoFactor">
                <label for="loginCodeDigit" class="form-label">兩步驟驗證碼</label>
                <input
                  id="loginCodeDigit"
                  type="text"
                  class="form-control"
                  v-model="codeDigit"
                  inputmode="numeric"
                  autocomplete="one-time-code"
                  placeholder="請輸入 Google Authenticator 驗證碼"
                />
              </div>

              <!-- Remember me + Forgot password -->
              <div class="d-flex justify-content-between align-items-center mb-3">
                <div class="form-check">
                  <input
                    id="rememberMe"
                    class="form-check-input"
                    type="checkbox"
                    v-model="rememberMe"
                  />
                  <label class="form-check-label" for="rememberMe">記住我</label>
                </div>
                <a href="/Account/ForgotPassword" class="text-decoration-none">
                  忘記密碼
                </a>
              </div>

              <!-- Submit -->
              <button
                type="submit"
                class="btn btn-primary w-100"
                :disabled="state === 'submitting'"
              >
                <span v-if="state !== 'submitting'">登入</span>
                <span v-else class="d-inline-flex align-items-center gap-2">
                  <span
                    class="spinner-border spinner-border-sm"
                    role="status"
                    aria-hidden="true"
                  ></span>
                  處理中…
                </span>
              </button>

              <!-- Error message -->
              <div
                v-if="state === 'error' && errorMsg"
                class="alert alert-danger mt-3"
                role="alert"
              >
                {{ errorMsg }}
              </div>

              <!-- Success message -->
              <div
                v-if="state === 'success'"
                class="alert alert-success mt-3"
                role="alert"
              >
                登入成功，正在為您導頁…
              </div>
            </form>
          </div>
        </div>

        <!-- 額外：公司/系統資訊 -->
        <p class="text-center text-muted mt-3 mb-0" style="font-size: 0.9rem;">
          © 2025 電子發票系統
        </p>
      </div>
    </div>
  </div>
</template>

<style scoped>
/* 可選：微調卡片與間距 */
.card {
  border: none;
  border-radius: 0.75rem;
}
</style>
