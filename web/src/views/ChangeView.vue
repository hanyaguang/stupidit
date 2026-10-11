<script setup>
import { computed, onMounted, reactive, ref } from "vue"
import CheckList from "@/components/CheckList.vue"
import { api, closedStatus } from "@/api"
import { t } from "@/locale"

const assignments = ref([])
const computers = ref([])
const employees = ref([])
const loading = ref(true)
const loadError = ref("")
const editing = ref(false)
const saving = ref(false)
const error = ref("")

const form = reactive({
  id: null,
  hostname: [],
  username: [],
  assigndate: "",
  unassighdate: "",
})

const computerOptions = computed(() =>
  computers.value.map((item) => ({ id: item.id, label: t("common.paren", { name: item.hostname, extra: item.ip }) })),
)
const employeeOptions = computed(() =>
  employees.value.map((item) => ({ id: item.id, label: item.username })),
)

function statusOf(item) {
  return closedStatus(item.unassighdate, t("assign.inUse"), t("assign.returnedStatus"))
}

function resetForm(source) {
  form.id = source?.id ?? null
  form.hostname = source ? [...source.hostname] : []
  form.username = source ? [...source.username] : []
  form.assigndate = source?.assigndate || ""
  form.unassighdate = source?.unassighdate || ""
}

async function load() {
  loading.value = true
  loadError.value = ""
  try {
    const [assignmentRows, computerRows, employeeRows] = await Promise.all([
      api("/api/assignments/"),
      api("/api/computers/"),
      api("/api/employees/"),
    ])
    assignments.value = assignmentRows
    computers.value = computerRows
    employees.value = employeeRows
  } catch (err) {
    loadError.value = err.message
  } finally {
    loading.value = false
  }
}

function startCreate() {
  resetForm()
  error.value = ""
  editing.value = true
}

function startEdit(item) {
  resetForm(item)
  error.value = ""
  editing.value = true
}

function cancel() {
  editing.value = false
  error.value = ""
}

async function save() {
  saving.value = true
  error.value = ""
  const payload = {
    hostname: form.hostname.map(Number),
    username: form.username.map(Number),
    assigndate: form.assigndate,
    unassighdate: form.unassighdate || null,
  }
  try {
    if (form.id) await api(`/api/assignments/${form.id}/`, { method: "PATCH", body: payload })
    else await api("/api/assignments/", { method: "POST", body: payload })
    editing.value = false
    await load()
  } catch (err) {
    error.value = err.message
  } finally {
    saving.value = false
  }
}

async function remove(item) {
  if (!window.confirm(t("assign.confirmDelete"))) return
  try {
    await api(`/api/assignments/${item.id}/`, { method: "DELETE" })
    if (form.id === item.id) cancel()
    await load()
  } catch (err) {
    loadError.value = err.message
  }
}

function names(rows, key) {
  return rows.map((item) => item[key]).join(t("common.nameSep")) || t("common.dash")
}

onMounted(load)
</script>

<template>
  <section>
    <header class="page-head">
      <div>
        <h3>{{ t("assign.title") }}</h3>
        <p>{{ t("assign.intro") }}</p>
      </div>
      <button type="button" class="btn" @click="startCreate">{{ t("assign.add") }}</button>
    </header>

    <form v-if="editing" class="panel" @submit.prevent="save">
      <div class="form-grid">
        <div class="check-field span-2">
          {{ t("assign.computers") }}
          <CheckList v-model="form.hostname" :options="computerOptions" :empty-text="t('assign.needComputers')" />
        </div>
        <div class="check-field span-2">
          {{ t("assign.staff") }}
          <CheckList v-model="form.username" :options="employeeOptions" :empty-text="t('assign.needStaff')" />
        </div>
        <label class="field">{{ t("assign.assigned") }}<input v-model="form.assigndate" type="date" required /></label>
        <label class="field">{{ t("assign.returned") }}<input v-model="form.unassighdate" type="date" /></label>
      </div>
      <p v-if="error" class="error">{{ error }}</p>
      <div class="form-actions">
        <button class="btn" :disabled="saving">{{ saving ? t("common.saving") : t("common.save") }}</button>
        <button type="button" class="btn-ghost" @click="cancel">{{ t("common.cancel") }}</button>
      </div>
    </form>

    <p v-if="loadError" class="error">{{ loadError }}</p>
    <p v-else-if="loading" class="muted">{{ t("common.loading") }}</p>
    <p v-else-if="assignments.length === 0" class="muted">{{ t("assign.empty") }}</p>
    <div v-else class="table-wrap">
      <table>
        <thead>
          <tr>
            <th>{{ t("common.status") }}</th>
            <th>{{ t("assign.computers") }}</th>
            <th>{{ t("assign.staff") }}</th>
            <th>{{ t("assign.assigned") }}</th>
            <th>{{ t("assign.returned") }}</th>
            <th>{{ t("common.actions") }}</th>
          </tr>
        </thead>
        <tbody>
          <tr v-for="item in assignments" :key="item.id">
            <td>
              <span class="badge" :class="statusOf(item).on ? 'badge-on' : 'badge-off'">{{ statusOf(item).text }}</span>
            </td>
            <td>{{ names(item.computers, "hostname") }}</td>
            <td>{{ names(item.employees, "username") }}</td>
            <td>{{ item.assigndate }}</td>
            <td>{{ item.unassighdate || t("common.dash") }}</td>
            <td class="row-actions">
              <button type="button" class="btn-text" @click="startEdit(item)">{{ t("common.edit") }}</button>
              <button type="button" class="btn-danger" @click="remove(item)">{{ t("common.delete") }}</button>
            </td>
          </tr>
        </tbody>
      </table>
    </div>
  </section>
</template>
