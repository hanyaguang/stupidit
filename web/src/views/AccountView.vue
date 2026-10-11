<script setup>
import { computed, onMounted, reactive, ref } from "vue"
import CheckList from "@/components/CheckList.vue"
import { api } from "@/api"
import { t } from "@/locale"

const accounts = ref([])
const firms = ref([])
const loading = ref(true)
const loadError = ref("")
const editor = ref(false)
const saving = ref(false)
const error = ref("")
const form = reactive({
  id: null,
  username: "",
  password: "",
  confirm: "",
  firms: [],
})

const firmOptions = computed(() =>
  firms.value.map((item) => ({ id: item.id, label: item.code ? `${item.name}（${item.code}）` : item.name })),
)

function scopeOf(item) {
  if (item.staff) return t("accounts.manager")
  if (item.sees_all) return t("accounts.all")
  return item.firms.map((firm) => firm.name).join(t("common.list")) || t("accounts.all")
}

async function load() {
  loading.value = true
  loadError.value = ""
  try {
    const [accountRows, firmRows] = await Promise.all([api("/api/accounts/"), api("/api/firms/")])
    accounts.value = accountRows
    firms.value = firmRows
  } catch (err) {
    loadError.value = err.message
  } finally {
    loading.value = false
  }
}

function open(source) {
  Object.assign(form, {
    id: source ? source.id : null,
    username: source ? source.username : "",
    password: "",
    confirm: "",
    firms: source ? source.firms.map((firm) => firm.id) : [],
  })
  editor.value = true
  error.value = ""
}

function cancel() {
  editor.value = false
  error.value = ""
}

async function save() {
  saving.value = true
  error.value = ""
  const body = { firms: form.firms }
  if (!form.id || form.password || form.confirm) {
    body.password = form.password
    body.confirm = form.confirm
  }
  try {
    if (form.id) {
      await api(`/api/accounts/${form.id}/`, { method: "PATCH", body })
    } else {
      body.username = form.username.trim()
      await api("/api/accounts/", { method: "POST", body })
    }
    editor.value = false
    await load()
  } catch (err) {
    error.value = err.message
  } finally {
    saving.value = false
  }
}

async function remove(item) {
  if (!window.confirm(t("accounts.delete", { name: item.username }))) return
  error.value = ""
  try {
    await api(`/api/accounts/${item.id}/`, { method: "DELETE" })
    if (form.id === item.id) editor.value = false
    await load()
  } catch (err) {
    error.value = err.message
  }
}

onMounted(load)
</script>

<template>
  <div>
    <header class="page-head">
      <div>
        <h3>{{ t("accounts.title") }}</h3>
        <p>{{ t("accounts.intro") }}</p>
      </div>
      <button type="button" class="btn" @click="open()">{{ t("accounts.add") }}</button>
    </header>

    <p v-if="loadError" class="error">{{ loadError }}</p>
    <p v-else-if="loading" class="muted">{{ t("common.loading") }}</p>

    <form v-if="editor" class="panel" @submit.prevent="save">
      <div class="form-grid">
        <label class="field">
          {{ t("accounts.username") }}
          <input v-model="form.username" :readonly="Boolean(form.id)" required maxlength="150" />
        </label>
        <label class="field">
          {{ t("accounts.password") }}
          <input v-model="form.password" type="password" maxlength="128" autocomplete="new-password" :required="!form.id" />
          <span v-if="form.id" class="muted">{{ t("accounts.passwordHint") }}</span>
        </label>
        <label class="field">
          {{ t("accounts.confirm") }}
          <input v-model="form.confirm" type="password" maxlength="128" autocomplete="new-password" :required="!form.id || Boolean(form.password)" />
        </label>
        <div class="check-field span-2">
          {{ t("accounts.firms") }}
          <CheckList v-model="form.firms" :options="firmOptions" :empty-text="t('accounts.needFirm')" />
        </div>
      </div>
      <p v-if="error" class="error">{{ error }}</p>
      <div class="form-actions">
        <button class="btn" :disabled="saving">{{ saving ? t("common.saving") : t("common.save") }}</button>
        <button type="button" class="btn-ghost" @click="cancel">{{ t("common.cancel") }}</button>
      </div>
    </form>

    <p v-if="!loading && accounts.length === 0" class="muted">{{ t("accounts.empty") }}</p>
    <div v-else-if="!loading" class="table-wrap">
      <table>
        <thead>
          <tr>
            <th>{{ t("accounts.username") }}</th>
            <th>{{ t("accounts.scope") }}</th>
            <th>{{ t("common.actions") }}</th>
          </tr>
        </thead>
        <tbody>
          <tr v-for="item in accounts" :key="item.id">
            <td>{{ item.username }}</td>
            <td>{{ scopeOf(item) }}</td>
            <td class="row-actions">
              <template v-if="!item.staff">
                <button type="button" class="btn-text" @click="open(item)">{{ t("common.edit") }}</button>
                <button type="button" class="btn-danger" @click="remove(item)">{{ t("common.delete") }}</button>
              </template>
            </td>
          </tr>
        </tbody>
      </table>
    </div>
  </div>
</template>
