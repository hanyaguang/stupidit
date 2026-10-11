<script setup>
import { computed, onMounted, onUnmounted, reactive, ref } from "vue"
import { api } from "@/api"
import RemoteDesktop from "@/components/RemoteDesktop.vue"
import { localeTag, t } from "@/locale"

const computers = ref([])
const employees = ref([])
const firms = ref([])
const loading = ref(true)
const loadError = ref("")
const keyword = ref("")
const firmFilter = ref("")
const editing = ref(false)
const remoteTarget = ref(null)
const saving = ref(false)
const error = ref("")

function emptyForm() {
  return {
    id: null,
    hostname: "",
    ip: "",
    computerusernames: "",
    username: "",
    cpu: "",
    ram: "",
    graphiccard: "",
    motherboard: "",
    model: "",
    sn: "",
    firm: "",
    purchasedate: "",
    scrapdate: "",
    remark: "",
  }
}

const form = reactive(emptyForm())

const filtered = computed(() => {
  const q = keyword.value.trim().toLowerCase()
  return computers.value.filter((item) => {
    if (firmFilter.value && String(item.firm || "") !== firmFilter.value) return false
    if (!q) return true
    return [item.hostname, item.sn, item.ip, item.owner_name, item.firm_name, item.firm_code, item.model, item.remark, item.computerusernames, item.cpu, presenceOf(item).text]
      .join(" ")
      .toLowerCase()
      .includes(q)
  })
})

function resetForm(source) {
  Object.assign(form, emptyForm(), source || {})
}

function startCreate() {
  resetForm()
  error.value = ""
  editing.value = true
}

function startEdit(item) {
  resetForm({
    id: item.id,
    hostname: item.hostname,
    ip: item.ip,
    computerusernames: item.computerusernames,
    username: item.username || "",
    cpu: item.cpu,
    ram: item.ram,
    graphiccard: item.graphiccard,
    motherboard: item.motherboard,
    model: item.model,
    sn: item.sn,
    firm: item.firm || "",
    purchasedate: item.purchasedate || "",
    scrapdate: item.scrapdate || "",
    remark: item.remark,
  })
  error.value = ""
  editing.value = true
}

function cancel() {
  editing.value = false
  error.value = ""
}

async function load({ silent = false } = {}) {
  if (!silent) loading.value = true
  if (!silent) loadError.value = ""
  try {
    const [computerRows, employeeRows, firmRows] = await Promise.all([
      api("/api/computers/"),
      api("/api/employees/"),
      api("/api/firms/"),
    ])
    computers.value = computerRows
    employees.value = employeeRows
    firms.value = firmRows
  } catch (err) {
    if (!silent) loadError.value = err.message
  } finally {
    loading.value = false
  }
}

function openRemote(item) {
  if (!item.remote_ready) return
  remoteTarget.value = { id: item.id, hostname: item.hostname }
}

async function save() {
  saving.value = true
  error.value = ""
  const payload = {
    hostname: form.hostname,
    ip: form.ip,
    computerusernames: form.computerusernames,
    username: form.username === "" ? null : Number(form.username),
    cpu: form.cpu,
    ram: form.ram,
    graphiccard: form.graphiccard,
    motherboard: form.motherboard,
    model: form.model,
    sn: form.sn,
    firm: form.firm === "" ? null : Number(form.firm),
    purchasedate: form.purchasedate,
    scrapdate: form.scrapdate || null,
    remark: form.remark,
  }
  try {
    if (form.id) await api(`/api/computers/${form.id}/`, { method: "PATCH", body: payload })
    else await api("/api/computers/", { method: "POST", body: payload })
    editing.value = false
    await load()
  } catch (err) {
    error.value = err.message
  } finally {
    saving.value = false
  }
}

async function remove(item) {
  if (!window.confirm(t("computer.confirmDelete", { name: item.hostname }))) return
  try {
    await api(`/api/computers/${item.id}/`, { method: "DELETE" })
    if (form.id === item.id) cancel()
    await load()
  } catch (err) {
    loadError.value = err.message
  }
}

function ownerText(item) {
  return item.owner_name || t("common.unassigned")
}

function presenceOf(item) {
  const seen = item.last_seen ? t("computer.seen", { time: formatSeen(item.last_seen) }) : t("computer.never")
  if (item.online === "online") return { text: t("computer.online"), badge: "badge-on", title: seen }
  if (item.online === "offline") return { text: t("computer.offline"), badge: "badge-off", title: seen }
  return { text: t("computer.unknown"), badge: "badge-idle", title: seen }
}

function formatSeen(value) {
  const date = new Date(value)
  if (Number.isNaN(date.getTime())) return value
  return date.toLocaleString(localeTag(), { hour12: false })
}

let refreshTimer = 0
onMounted(() => {
  load()
  refreshTimer = setInterval(() => {
    if (!editing.value && !remoteTarget.value) load({ silent: true })
  }, 8000)
})
onUnmounted(() => clearInterval(refreshTimer))
</script>

<template>
  <section>
    <header class="page-head">
      <div>
        <h3>{{ t("computer.title") }}</h3>
        <p>{{ t("computer.intro") }}</p>
      </div>
      <button type="button" class="btn" @click="startCreate">{{ t("computer.add") }}</button>
    </header>

    <form v-if="editing" class="panel" @submit.prevent="save">
      <div class="form-grid">
        <label class="field">{{ t("computer.hostname") }}<input v-model="form.hostname" required maxlength="64" /></label>
        <label class="field">SN<input v-model="form.sn" required maxlength="128" /></label>
        <label class="field">{{ t("computer.ip") }}<input v-model="form.ip" required maxlength="64" /></label>
        <label class="field">{{ t("computer.account") }}<input v-model="form.computerusernames" required maxlength="128" /></label>
        <label class="field">{{ t("computer.firm") }}
          <select v-model="form.firm" required>
            <option value="">{{ t("common.choose") }}</option>
            <option v-for="firm in firms" :key="firm.id" :value="firm.id">{{ t("common.paren", { name: firm.name, extra: firm.code }) }}</option>
          </select>
        </label>
        <label class="field">{{ t("computer.user") }}
          <select v-model="form.username">
            <option value="">{{ t("common.unassigned") }}</option>
            <option v-for="emp in employees" :key="emp.id" :value="emp.id">{{ emp.username }}</option>
          </select>
        </label>
        <label class="field">{{ t("computer.cpu") }}<input v-model="form.cpu" required maxlength="160" /></label>
        <label class="field">{{ t("computer.ram") }}<input v-model="form.ram" required maxlength="64" /></label>
        <label class="field">{{ t("computer.gpu") }}<input v-model="form.graphiccard" required maxlength="160" /></label>
        <label class="field">{{ t("computer.board") }}<input v-model="form.motherboard" required maxlength="160" /></label>
        <label class="field">{{ t("computer.model") }}<input v-model="form.model" required maxlength="160" /></label>
        <label class="field">{{ t("computer.bought") }}<input v-model="form.purchasedate" type="date" required /></label>
        <label class="field">{{ t("computer.scrap") }}<input v-model="form.scrapdate" type="date" /></label>
        <label class="field span-2">{{ t("computer.remark") }}<textarea v-model="form.remark" /></label>
      </div>
      <p v-if="error" class="error">{{ error }}</p>
      <div class="form-actions">
        <button class="btn" :disabled="saving">{{ saving ? t("common.saving") : t("common.save") }}</button>
        <button type="button" class="btn-ghost" @click="cancel">{{ t("common.cancel") }}</button>
      </div>
    </form>

    <div class="toolbar">
      <select v-model="firmFilter">
        <option value="">{{ t("computer.allFirms") }}</option>
        <option v-for="firm in firms" :key="firm.id" :value="String(firm.id)">{{ firm.name }}</option>
      </select>
      <input v-model="keyword" type="search" :placeholder="t('computer.search')" />
    </div>

    <p v-if="loadError" class="error">{{ loadError }}</p>
    <p v-else-if="loading" class="muted">{{ t("common.loading") }}</p>
    <p v-else-if="computers.length === 0" class="muted">{{ t("computer.empty") }}</p>
    <p v-else-if="filtered.length === 0" class="muted">{{ t("computer.noMatch") }}</p>
    <div v-else class="table-wrap">
      <table>
        <thead>
          <tr>
            <th>{{ t("computer.hostname") }}</th>
            <th>{{ t("computer.online") }}</th>
            <th>{{ t("computer.firm") }}</th>
            <th>SN</th>
            <th>{{ t("computer.ip") }}</th>
            <th>{{ t("computer.account") }}</th>
            <th>{{ t("computer.user") }}</th>
            <th>{{ t("computer.cpu") }}</th>
            <th>{{ t("computer.ram") }}</th>
            <th>{{ t("computer.gpu") }}</th>
            <th>{{ t("computer.board") }}</th>
            <th>{{ t("computer.model") }}</th>
            <th>{{ t("computer.bought") }}</th>
            <th>{{ t("computer.scrap") }}</th>
            <th>{{ t("computer.remark") }}</th>
            <th>{{ t("common.actions") }}</th>
          </tr>
        </thead>
        <tbody>
          <tr v-for="item in filtered" :key="item.id">
            <td>{{ item.hostname }}</td>
            <td>
              <span class="badge" :class="presenceOf(item).badge" :title="presenceOf(item).title">{{ presenceOf(item).text }}</span>
            </td>
            <td>{{ item.firm_name || t("common.dash") }}</td>
            <td>{{ item.sn || t("common.dash") }}</td>
            <td>{{ item.ip }}</td>
            <td>{{ item.computerusernames }}</td>
            <td>
              <span class="badge" :class="item.owner_name ? 'badge-on' : 'badge-idle'">{{ ownerText(item) }}</span>
            </td>
            <td>{{ item.cpu }}</td>
            <td>{{ item.ram }}</td>
            <td>{{ item.graphiccard }}</td>
            <td>{{ item.motherboard }}</td>
            <td>{{ item.model }}</td>
            <td>{{ item.purchasedate || t("common.dash") }}</td>
            <td>{{ item.scrapdate || t("common.dash") }}</td>
            <td class="cell-note">{{ item.remark || t("common.dash") }}</td>
            <td class="row-actions">
              <button type="button" class="btn-text" :disabled="!item.remote_ready" :title="item.remote_ready ? '' : t('computer.remoteOffline')" @click="openRemote(item)">{{ t("computer.remote") }}</button>
              <button type="button" class="btn-text" @click="startEdit(item)">{{ t("common.edit") }}</button>
              <button type="button" class="btn-danger" @click="remove(item)">{{ t("common.delete") }}</button>
            </td>
          </tr>
        </tbody>
      </table>
    </div>
    <RemoteDesktop
      v-if="remoteTarget"
      :computer-id="remoteTarget.id"
      :hostname="remoteTarget.hostname"
      @close="remoteTarget = null"
    />
  </section>
</template>
