<script setup>
import { computed, ref, watch } from "vue"
import { useRoute, useRouter } from "vue-router"
import { api, clearToken, getToken } from "@/api"
import LanguageSwitch from "@/components/LanguageSwitch.vue"
import PasswordDialog from "@/components/PasswordDialog.vue"
import ThemeSwitch from "@/components/ThemeSwitch.vue"
import { t } from "@/locale"

const route = useRoute()
const router = useRouter()
const isLogin = computed(() => route.path === "/login")
const username = ref("")
const staff = ref(false)
const passwordOpen = ref(false)

async function loadUser() {
  if (!getToken()) {
    username.value = ""
    staff.value = false
    return
  }
  try {
    const me = await api("/api/auth/me/")
    username.value = me.username
    staff.value = Boolean(me.staff)
  } catch {
    username.value = ""
    staff.value = false
  }
}

async function logout() {
  try {
    await api("/api/auth/logout/", { method: "POST" })
  } catch {
    // 服务端拒绝时仍然清除本地登录状态
  }
  clearToken()
  username.value = ""
  staff.value = false
  passwordOpen.value = false
  router.push("/login")
}

watch(() => route.path, () => {
  if (!isLogin.value) loadUser()
}, { immediate: true })
</script>

<template>
  <RouterView v-if="isLogin" />
  <div v-else class="shell">
    <aside class="sidebar">
      <div class="brand">
        <img src="/mark.png" alt="" />
        <div>
          <strong>{{ t("app.title") }}</strong>
          <span>{{ t("app.subtitle") }}</span>
        </div>
      </div>
      <nav class="nav-links">
        <RouterLink to="/home">
          <svg viewBox="0 0 24 24" aria-hidden="true"><rect x="3" y="4" width="18" height="12" rx="2" /><path d="M8 20h8M12 16v4" /></svg>
          {{ t("nav.computers") }}
        </RouterLink>
        <RouterLink to="/news">
          <svg viewBox="0 0 24 24" aria-hidden="true"><circle cx="9" cy="8" r="3" /><path d="M3.5 19c.6-2.8 2.8-4.5 5.5-4.5S14.4 16.2 15 19" /><circle cx="17" cy="9" r="2.2" /><path d="M16.2 14.6c2 .4 3.5 1.7 4.1 4" /></svg>
          {{ t("nav.people") }}
        </RouterLink>
        <RouterLink to="/about">
          <svg viewBox="0 0 24 24" aria-hidden="true"><path d="M7 7h11M15 4l3 3-3 3M17 17H6M9 14l-3 3 3 3" /></svg>
          {{ t("nav.assignments") }}
        </RouterLink>
        <RouterLink to="/nettest">
          <svg viewBox="0 0 24 24" aria-hidden="true"><path d="M4 12h3l2-5 4 10 2-5h5" /></svg>
          {{ t("nav.nettest") }}
        </RouterLink>
        <RouterLink v-if="staff" to="/accounts">
          <svg viewBox="0 0 24 24" aria-hidden="true"><circle cx="10" cy="8" r="3" /><path d="M4.5 19c.5-2.6 2.6-4 5.5-4s5 1.4 5.5 4" /><path d="M17 8h4M19 6v4" /></svg>
          {{ t("nav.accounts") }}
        </RouterLink>
      </nav>
      <div class="nav-user">
        <div class="side-switches">
          <LanguageSwitch />
          <ThemeSwitch />
        </div>
        <span v-if="username" class="who">{{ username }}</span>
        <button type="button" @click="passwordOpen = true">{{ t("nav.password") }}</button>
        <button type="button" @click="logout">{{ t("nav.logout") }}</button>
      </div>
    </aside>
    <main class="main-content">
      <RouterView></RouterView>
    </main>
    <PasswordDialog v-if="passwordOpen" @close="passwordOpen = false" />
  </div>
</template>

<style scoped>
.shell {
  display: flex;
  min-height: 100vh;
}

.sidebar {
  width: 232px;
  flex: none;
  display: flex;
  flex-direction: column;
  position: sticky;
  top: 0;
  height: 100vh;
  padding: 22px 14px 16px;
  background: var(--side-bg);
  color: var(--side-fg);
}

.brand {
  display: flex;
  align-items: center;
  gap: 12px;
  padding: 0 8px 22px;
}

.brand img {
  width: 40px;
  height: 40px;
  border-radius: 10px;
}

.brand strong {
  display: block;
  font-size: 16px;
  letter-spacing: 0.04em;
}

.brand span {
  display: block;
  margin-top: 2px;
  color: var(--side-muted);
  font-size: 12px;
}

.nav-links {
  display: flex;
  flex-direction: column;
  gap: 4px;
}

.nav-links a {
  display: flex;
  align-items: center;
  gap: 10px;
  height: 42px;
  padding: 0 12px;
  border-radius: 10px;
  color: var(--side-link);
  text-decoration: none;
  font-size: 15px;
}

.nav-links a svg {
  width: 18px;
  height: 18px;
  fill: none;
  stroke: currentColor;
  stroke-width: 1.7;
  stroke-linecap: round;
  stroke-linejoin: round;
}

.nav-links a:hover { background: var(--side-hover); color: var(--side-hover-fg); }

.nav-links a.router-link-active {
  background: var(--side-active-bg);
  color: var(--side-active-fg);
  box-shadow: var(--side-active-shadow);
}

.nav-user {
  margin-top: auto;
  display: flex;
  flex-direction: column;
  gap: 8px;
  padding: 16px 8px 0;
  border-top: 1px solid var(--side-line);
}

.side-switches {
  display: flex;
  flex-direction: column;
  gap: 8px;
}

.nav-user :deep(.theme-switch) { width: 100%; }

.who {
  color: var(--who);
  font-size: 13px;
  font-weight: 650;
}

.nav-user button {
  height: 34px;
  border: 1px solid var(--side-btn-border);
  border-radius: 9px;
  background: transparent;
  color: var(--side-fg);
  font: inherit;
  cursor: pointer;
}

.nav-user button:hover { background: var(--side-btn-hover); }

.main-content {
  flex: 1;
  min-width: 0;
  padding: 28px 32px 48px;
}

@media (max-width: 860px) {
  .shell { flex-direction: column; }

  .sidebar {
    width: 100%;
    height: auto;
    position: static;
    padding: 14px 14px 12px;
  }

  .brand { padding-bottom: 12px; }

  .nav-links { flex-direction: row; }

  .nav-links a { flex: 1; justify-content: center; }

  .nav-user {
    margin-top: 12px;
    flex-direction: row;
    flex-wrap: wrap;
    align-items: center;
    padding-top: 12px;
  }

  .side-switches { width: 100%; order: -1; }

  .who { margin-right: auto; }
  .nav-user button { padding: 0 12px; }

  .main-content { padding: 18px 14px 32px; }
}
</style>
