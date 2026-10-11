import { createRouter, createWebHistory } from "vue-router"
import { getToken } from "@/api"
import LoginView from "@/views/LoginView.vue"
import ComputerView from "@/views/ComputerView.vue"
import UserView from "@/views/UserView.vue"
import ChangeView from "@/views/ChangeView.vue"
import NetTestView from "@/views/NetTestView.vue"
import AccountView from "@/views/AccountView.vue"

const router = createRouter({
  history: createWebHistory(),
  routes: [
    { path: "/login", name: "login", component: LoginView, meta: { public: true } },
    { path: "/", redirect: "/home" },
    { path: "/home", name: "computers", component: ComputerView },
    { path: "/news", name: "users", component: UserView },
    { path: "/about", name: "changes", component: ChangeView },
    { path: "/nettest", name: "nettest", component: NetTestView },
    { path: "/accounts", name: "accounts", component: AccountView },
  ],
})

router.beforeEach((to) => {
  const loggedIn = Boolean(getToken())
  if (to.meta.public) {
    if (loggedIn && to.path === "/login") return "/home"
    return true
  }
  if (!loggedIn) return { path: "/login", query: { redirect: to.fullPath } }
  return true
})

export default router
