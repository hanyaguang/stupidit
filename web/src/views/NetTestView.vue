<script setup>
import { computed, onMounted, ref, watch } from "vue"
import { api } from "@/api"
import { localeTag, t } from "@/locale"

const firms = ref([])
const firmId = ref("")
const pingHost = ref("")
const tracertHost = ref("")
const shares = ref([])
const PRODUCTION_BASE = import.meta.env.VITE_PRODUCTION_BASE || window.location.origin
const testBase = window.location.origin
const serverChoice = ref("test")
const serverBase = computed(() => (serverChoice.value === "prod" ? PRODUCTION_BASE : testBase))
const passes = ref([])
const runs = ref([])
const selectedId = ref(null)
const loading = ref(true)
const loadError = ref("")
const saving = ref(false)
const error = ref("")
const copied = ref("")

const selected = computed(() => runs.value.find((item) => item.id === selectedId.value) || null)

function formatTime(value) {
  if (!value) return t("common.dash")
  const date = new Date(value)
  if (Number.isNaN(date.getTime())) return value
  return date.toLocaleString(localeTag(), { hour12: false })
}

function registrationText(value) {
  if (value === "未登记") return t("nettest.unregistered")
  if (value === "未归属公司") return t("nettest.unassigned")
  return value || t("common.dash")
}

function kindLabel(record) {
  const key = `nettest.kind.${record.kind}`
  const text = t(key)
  return text === key ? record.kind_label || record.kind : text
}

function resetProfile(data) {
  pingHost.value = data?.ping_host || ""
  tracertHost.value = data?.tracert_host || ""
  shares.value = (data?.shares || []).map((item) => ({ unc: item.unc, filename: item.filename }))
}

async function loadFirms() {
  firms.value = await api("/api/firms/")
  if (!firmId.value) firmId.value = firms.value.length ? String(firms.value[0].id) : "0"
}

async function loadFirm() {
  if (!firmId.value) {
    resetProfile()
    passes.value = []
    runs.value = []
    return
  }
  const [profile, passRows, runRows] = await Promise.all([
    api(`/api/nettest/profiles/${firmId.value}/`),
    api(`/api/nettest/passes/?firm=${firmId.value}`),
    api(`/api/nettest/runs/?firm=${firmId.value}`),
  ])
  resetProfile(profile)
  passes.value = passRows
  runs.value = runRows
  if (!runRows.some((item) => item.id === selectedId.value)) selectedId.value = runRows[0]?.id ?? null
}

async function saveProfile() {
  saving.value = true
  error.value = ""
  try {
    await api(`/api/nettest/profiles/${firmId.value}/`, {
      method: "PUT",
      body: {
        ping_host: pingHost.value,
        tracert_host: tracertHost.value,
        shares: shares.value,
      },
    })
    await loadFirm()
  } catch (err) {
    error.value = err.message
  } finally {
    saving.value = false
  }
}

async function createPass() {
  saving.value = true
  error.value = ""
  try {
    await api("/api/nettest/passes/", {
      method: "POST",
      body: { firm: Number(firmId.value), server_base: serverBase.value },
    })
    await loadFirm()
  } catch (err) {
    error.value = err.message
  } finally {
    saving.value = false
  }
}

async function copyText(text) {
  await navigator.clipboard.writeText(text)
  copied.value = text
}

function detailText(record) {
  const output = record.detail && record.detail.output
  return typeof output === "string" ? output : ""
}

function ssidText(record) {
  const ssid = record.detail && record.detail.ssid
  return typeof ssid === "string" ? ssid.trim() : ""
}

function fieldText(record, key) {
  const value = record.detail && record.detail[key]
  return typeof value === "string" ? value.trim() : ""
}

function adapterTexts(item, key) {
  const names = []
  for (const record of item.records || []) {
    if (record.kind !== "adapter") continue
    const name = key === "ssid" ? ssidText(record) : fieldText(record, key)
    if (name && !names.includes(name)) names.push(name)
  }
  return names
}

watch(firmId, () => {
  error.value = ""
  loadFirm().catch((err) => {
    loadError.value = err.message
  })
})

onMounted(async () => {
  try {
    await loadFirms()
    await loadFirm()
  } catch (err) {
    loadError.value = err.message
  } finally {
    loading.value = false
  }
})
</script>

<template>
  <section>
    <header class="page-head">
      <div>
        <h3>{{ t("nettest.title") }}</h3>
        <p>{{ t("nettest.intro") }}</p>
      </div>
    </header>

    <p v-if="loadError" class="error">{{ loadError }}</p>
    <p v-else-if="loading" class="muted">{{ t("common.loading") }}</p>
    <template v-else>
      <div class="toolbar">
        <select v-model="firmId">
          <option value="0">{{ t("nettest.unassigned") }}</option>
          <option v-for="firm in firms" :key="firm.id" :value="String(firm.id)">{{ t("common.paren", { name: firm.name, extra: firm.code }) }}</option>
        </select>
      </div>

      <form class="panel" @submit.prevent="saveProfile">
        <div class="form-grid">
          <label class="field">{{ t("nettest.ping") }}<input v-model="pingHost" required maxlength="253" :placeholder="t('nettest.pingHint')" /></label>
          <label class="field">{{ t("nettest.tracert") }}<input v-model="tracertHost" required maxlength="253" :placeholder="t('nettest.pingHint')" /></label>
        </div>
        <div class="share-list">
          <div v-for="(share, index) in shares" :key="index" class="share-row">
            <label class="field">{{ t("nettest.share") }}<input v-model="share.unc" required :placeholder="t('nettest.shareHint')" /></label>
            <label class="field">{{ t("nettest.filename") }}<input v-model="share.filename" required maxlength="128" placeholder="speed.bin" /></label>
            <button type="button" class="btn-ghost" @click="shares.splice(index, 1)">{{ t("nettest.remove") }}</button>
          </div>
          <button type="button" class="btn-ghost" @click="shares.push({ unc: '', filename: '' })">{{ t("nettest.addShare") }}</button>
        </div>
        <p v-if="error" class="error">{{ error }}</p>
        <div class="form-actions">
          <button class="btn" :disabled="saving">{{ saving ? t("common.saving") : t("nettest.save") }}</button>
        </div>
      </form>

      <section class="section">
        <header class="section-head">
          <div>
            <h3>{{ t("nettest.passes") }}</h3>
            <p>{{ t("nettest.passHint") }}</p>
          </div>
        </header>
        <div class="form-grid">
          <label class="field span-2">{{ t("nettest.server") }}
            <select v-model="serverChoice">
              <option value="test">{{ t("nettest.serverTest") }}　{{ testBase }}</option>
              <option value="prod">{{ t("nettest.serverProd") }}　{{ PRODUCTION_BASE }}</option>
            </select>
          </label>
        </div>
        <div class="form-actions">
          <button type="button" class="btn" :disabled="saving" @click="createPass">{{ t("nettest.create") }}</button>
        </div>
        <p v-if="passes.length === 0" class="muted">{{ t("nettest.noPasses") }}</p>
        <div v-else class="table-wrap">
          <table>
            <thead>
              <tr>
                <th>{{ t("nettest.expires") }}</th>
                <th>{{ t("nettest.link") }}</th>
                <th>{{ t("common.actions") }}</th>
              </tr>
            </thead>
            <tbody>
              <tr v-for="item in passes" :key="item.id">
                <td>{{ formatTime(item.expires_at) }}</td>
                <td class="cell-note">{{ item.download_url }}</td>
                <td class="row-actions">
                  <button type="button" class="btn-text" @click="copyText(item.download_url)">{{ copied === item.download_url ? t("nettest.copied") : t("nettest.copy") }}</button>
                </td>
              </tr>
            </tbody>
          </table>
        </div>
      </section>

      <section class="section">
        <header class="section-head">
          <div>
            <h3>{{ t("nettest.results") }}</h3>
            <p>{{ t("nettest.resultHint") }}</p>
          </div>
        </header>
        <p v-if="runs.length === 0" class="muted">{{ t("nettest.noRuns") }}</p>
        <div v-else class="table-wrap">
          <table>
            <thead>
              <tr>
                <th>{{ t("nettest.hostname") }}</th>
                <th>{{ t("nettest.registration") }}</th>
                <th>{{ t("nettest.user") }}</th>
                <th>{{ t("nettest.tested") }}</th>
                <th>{{ t("nettest.description") }}</th>
                <th>{{ t("nettest.wifi") }}</th>
                <th>{{ t("nettest.count") }}</th>
                <th>{{ t("common.actions") }}</th>
              </tr>
            </thead>
            <tbody>
              <tr v-for="item in runs" :key="item.id">
                <td>{{ item.hostname }}</td>
                <td>{{ registrationText(item.computer_label) }}</td>
                <td>{{ item.windows_user }}</td>
                <td>{{ formatTime(item.tested_at) }}</td>
                <td class="cell-note">{{ adapterTexts(item, "description").join(t("common.parts")) || t("common.dash") }}</td>
                <td>{{ adapterTexts(item, "ssid").join(t("common.nameSep")) || t("common.dash") }}</td>
                <td>{{ t("nettest.countValue", { count: item.records.length }) }}</td>
                <td class="row-actions">
                  <button type="button" class="btn-text" @click="selectedId = item.id">{{ t("nettest.view") }}</button>
                </td>
              </tr>
            </tbody>
          </table>
        </div>

        <div v-if="selected" class="record-list">
          <article v-for="record in selected.records" :key="record.id" class="record">
            <header>
              <span class="badge" :class="record.ok === true ? 'badge-on' : record.ok === false ? 'badge-off' : 'badge-idle'">{{ kindLabel(record) }}</span>
              <strong>{{ record.title }}</strong>
            </header>
            <p v-if="fieldText(record, 'description')">{{ t("nettest.descriptionLine", { name: fieldText(record, "description") }) }}</p>
            <p v-if="ssidText(record)">{{ t("nettest.wifiLine", { name: ssidText(record) }) }}</p>
            <p>{{ record.summary || t("common.dash") }}</p>
            <pre v-if="detailText(record)">{{ detailText(record) }}</pre>
          </article>
        </div>
      </section>
    </template>
  </section>
</template>

<style scoped>
.share-list { margin-top: 14px; display: flex; flex-direction: column; gap: 10px; }
.share-row { display: grid; grid-template-columns: minmax(0, 2fr) minmax(160px, 1fr) auto; gap: 12px; align-items: end; }
.record-list { margin-top: 16px; display: flex; flex-direction: column; gap: 10px; }
.record { padding: 12px 14px; border: 1px solid var(--line); border-radius: 12px; background: var(--card); }
.record header { display: flex; align-items: center; gap: 8px; margin-bottom: 6px; }
.record p { color: var(--ink-soft); }
.record pre {
  margin: 8px 0 0;
  padding: 10px 12px;
  max-height: 220px;
  overflow: auto;
  white-space: pre-wrap;
  background: var(--paper);
  border-radius: 10px;
  font: 12px/1.5 Consolas, "Microsoft YaHei", sans-serif;
}
@media (max-width: 720px) {
  .share-row { grid-template-columns: 1fr; }
}
</style>
