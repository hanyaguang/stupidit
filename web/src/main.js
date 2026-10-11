import { createApp } from "vue"
import App from "./App.vue"
import router from "./router"
import { setUnauthorizedHandler } from "./api"
import { applyLocale, locale } from "./locale"
import { applyTheme, getTheme } from "./theme"
import "./styles.css"

applyTheme(getTheme())
applyLocale(locale.value)

setUnauthorizedHandler(() => {
  if (router.currentRoute.value.path !== "/login") {
    router.push({ path: "/login", query: { redirect: router.currentRoute.value.fullPath } })
  }
})

createApp(App).use(router).mount("#app")
