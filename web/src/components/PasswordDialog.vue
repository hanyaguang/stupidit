<script setup>
import { ref } from "vue"
import { api } from "@/api"
import { t } from "@/locale"

const emit = defineEmits(["close"])
const oldPassword = ref("")
const newPassword = ref("")
const confirmPassword = ref("")
const error = ref("")
const done = ref(false)
const saving = ref(false)

async function submit() {
  saving.value = true
  error.value = ""
  try {
    await api("/api/auth/password/", {
      method: "POST",
      body: {
        old_password: oldPassword.value,
        new_password: newPassword.value,
        confirm_password: confirmPassword.value,
      },
    })
    done.value = true
  } catch (err) {
    error.value = err.message
  } finally {
    saving.value = false
  }
}
</script>

<template>
  <div class="backdrop" @click.self="emit('close')" @keydown.esc="emit('close')">
    <form class="dialog" @submit.prevent="submit">
      <h3>{{ t("password.title") }}</h3>
      <p v-if="done" class="ok">{{ t("password.done") }}</p>
      <template v-else>
        <p class="muted">{{ t("password.hint") }}</p>
        <label class="field">{{ t("password.current") }}
          <input v-model="oldPassword" type="password" required autocomplete="current-password" autofocus />
        </label>
        <label class="field">{{ t("password.new") }}
          <input v-model="newPassword" type="password" required autocomplete="new-password" />
        </label>
        <label class="field">{{ t("password.confirm") }}
          <input v-model="confirmPassword" type="password" required autocomplete="new-password" />
        </label>
        <p v-if="error" class="error">{{ error }}</p>
      </template>
      <div class="form-actions">
        <button v-if="done" type="button" class="btn" @click="emit('close')">{{ t("password.finish") }}</button>
        <template v-else>
          <button class="btn" :disabled="saving">{{ saving ? t("common.saving") : t("common.save") }}</button>
          <button type="button" class="btn-ghost" @click="emit('close')">{{ t("common.cancel") }}</button>
        </template>
      </div>
    </form>
  </div>
</template>

<style scoped>
.backdrop {
  position: fixed;
  inset: 0;
  z-index: 20;
  display: flex;
  align-items: center;
  justify-content: center;
  padding: 24px 16px;
  background: var(--backdrop);
}

.dialog {
  width: min(420px, 100%);
  background: var(--card);
  border: 1px solid var(--line);
  border-radius: 16px;
  padding: 22px 22px 18px;
  box-shadow: 0 24px 48px rgba(22, 20, 16, 0.22);
}

h3 { margin-bottom: 8px; }
.dialog .field { margin-top: 12px; }
.ok { color: var(--ok-fg); font-size: 14px; line-height: 1.6; }
</style>
