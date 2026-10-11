<script setup>
import { ref } from "vue"
import { useRoute, useRouter } from "vue-router"
import { api, setToken } from "@/api"
import LanguageSwitch from "@/components/LanguageSwitch.vue"
import ThemeSwitch from "@/components/ThemeSwitch.vue"
import { t } from "@/locale"

const route = useRoute()
const router = useRouter()
const username = ref("")
const password = ref("")
const error = ref("")
const saving = ref(false)

function nextPath() {
  const target = route.query.redirect
  if (typeof target === "string" && target.startsWith("/") && !target.startsWith("//")) return target
  return "/home"
}

async function submit() {
  saving.value = true
  error.value = ""
  try {
    const data = await api("/api/auth/login/", {
      method: "POST",
      auth: false,
      body: { username: username.value, password: password.value },
    })
    setToken(data.token)
    router.push(nextPath())
  } catch (err) {
    error.value = err.message
  } finally {
    saving.value = false
  }
}
</script>

<template>
  <div class="login-page">
    <form class="login-card" @submit.prevent="submit">
      <div class="login-brand">
        <img src="/mark.png" alt="" />
        <div>
          <strong>{{ t("app.title") }}</strong>
          <span>{{ t("app.tagline") }}</span>
        </div>
      </div>
      <div class="login-switches">
        <LanguageSwitch surface="card" />
        <ThemeSwitch surface="card" />
      </div>
      <h1>{{ t("login.heading") }}</h1>
      <p>{{ t("login.intro") }}</p>
      <label class="field">{{ t("login.username") }}
        <input v-model="username" required autocomplete="username" maxlength="150" />
      </label>
      <label class="field">{{ t("login.password") }}
        <input v-model="password" type="password" required autocomplete="current-password" />
      </label>
      <p v-if="error" class="error">{{ error }}</p>
      <button class="btn" :disabled="saving">{{ saving ? t("login.submitting") : t("login.submit") }}</button>
      <div class="login-downloads">
        <span>{{ t("login.downloads") }}</span>
        <a href="/download/windows">{{ t("login.windows") }}</a>
        <a href="/download/macos">{{ t("login.macos") }}</a>
      </div>
    </form>
  </div>
</template>

<style scoped>
.login-page {
  min-height: 100vh;
  display: flex;
  align-items: center;
  justify-content: center;
  padding: 32px 16px;
  background: var(--login-bg);
}

.login-card {
  width: min(420px, 100%);
  background: var(--card);
  border-radius: calc(var(--radius) + 2px);
  padding: 28px 26px 24px;
  box-shadow: var(--login-shadow);
}

.login-brand {
  display: flex;
  align-items: center;
  gap: 12px;
  margin-bottom: 22px;
}

.login-brand img {
  width: 48px;
  height: 48px;
  border-radius: 12px;
}

.login-brand strong {
  display: block;
  font-size: 16px;
  letter-spacing: 0.04em;
}

.login-brand span {
  display: block;
  margin-top: 2px;
  color: var(--muted);
  font-size: 13px;
}

.login-switches {
  display: flex;
  flex-direction: column;
  gap: 8px;
  margin-bottom: 18px;
}

h1 {
  margin: 0;
  font-size: 28px;
  letter-spacing: -0.03em;
}

.login-card > p {
  margin: 6px 0 18px;
  color: var(--muted);
}

.login-card .field + .field { margin-top: 12px; }

.login-card .btn {
  width: 100%;
  margin-top: 18px;
}

.login-downloads {
  display: flex;
  flex-wrap: wrap;
  gap: 8px 14px;
  margin-top: 16px;
  color: var(--muted);
  font-size: 13px;
}

.login-downloads a {
  color: var(--accent, #2f6f62);
}
</style>
