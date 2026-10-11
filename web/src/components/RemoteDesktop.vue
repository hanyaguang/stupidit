<script setup>
import { onBeforeUnmount, onMounted, ref } from "vue"
import { api, apiBlob, apiForm, getToken } from "@/api"
import { t } from "@/locale"

const props = defineProps({
  computerId: { type: Number, required: true },
  hostname: { type: String, default: "" },
})
const emit = defineEmits(["close"])

const status = ref(t("computer.remoteWaiting"))
const failed = ref(false)
const fullscreen = ref(false)
const screenCurrent = ref(1)
const screenCount = ref(1)
const adminUser = ref("")
const adminPassword = ref("")
const linked = ref(false)
const fileBusy = ref(false)
const fileNote = ref("")
const filesOpen = ref(false)
const folder = ref("desktop")
const remoteFiles = ref([])
const panel = ref(null)
const screen = ref(null)
const picker = ref(null)
let rfb = null
let timer = 0
let sessionId = 0
let closed = false
let connecting = false

function wsUrl() {
  const protocol = location.protocol === "https:" ? "wss" : "ws"
  const token = encodeURIComponent(getToken())
  return `${protocol}://${location.host}/remote/view/${sessionId}?token=${token}`
}

async function connect() {
  if (connecting || rfb) return
  connecting = true
  const module = await import("@novnc/novnc")
  const RFB = module.default
  rfb = new RFB(screen.value, wsUrl())
  rfb.scaleViewport = true
  rfb.background = "#111111"
  rfb.addEventListener("connect", () => {
    linked.value = true
    status.value = t("computer.remoteConnected")
  })
  rfb.addEventListener("disconnect", () => {
    linked.value = false
    if (!closed) status.value = t("computer.remoteEnded")
  })
  rfb.addEventListener("desktopname", (event) => {
    const name = event.detail?.name || ""
    const match = /^Stupidit (\d+)\/(\d+)$/.exec(name)
    if (match) {
      screenCurrent.value = Number(match[1])
      screenCount.value = Number(match[2])
      if (status.value === t("computer.remoteUac") || status.value === t("computer.remoteUacMissing") || status.value === t("computer.remoteUacSent") || status.value === t("computer.remoteUacNone"))
        status.value = t("computer.remoteConnected")
      return
    }
    if (name === "Stupidit uac-live") status.value = t("computer.remoteUac")
    if (name === "Stupidit uac") status.value = t("computer.remoteUacMissing")
    if (name === "Stupidit uac-sent") status.value = t("computer.remoteUacSent")
    if (name === "Stupidit uac-none") status.value = t("computer.remoteUacNone")
  })
}

function submitUac() {
  const user = adminUser.value.trim()
  const password = adminPassword.value
  if (!user || !password || !rfb) return
  const bytes = new TextEncoder().encode(JSON.stringify({ user, password }))
  let binary = ""
  for (const byte of bytes) binary += String.fromCharCode(byte)
  rfb.clipboardPasteFrom("STUPIDIT UAC " + btoa(binary))
  adminPassword.value = ""
}

function nextScreen() {
  rfb?.clipboardPasteFrom("STUPIDIT SCREEN")
}

function folderLabel(id) {
  if (id === "documents") return t("computer.remoteFolderDocuments")
  if (id === "downloads") return t("computer.remoteFolderDownloads")
  return t("computer.remoteFolderDesktop")
}

function formatSize(size) {
  if (size < 1024) return `${size} B`
  if (size < 1024 * 1024) return `${Math.ceil(size / 1024)} KB`
  return `${(size / (1024 * 1024)).toFixed(1)} MB`
}

async function waitTransfer(id) {
  for (let attempt = 0; attempt < 60; attempt += 1) {
    const row = await api(`/api/remote/sessions/${sessionId}/transfers/${id}/`)
    if (row.state === "done" || row.state === "ready" || row.state === "failed") return row
    await new Promise((resolve) => setTimeout(resolve, 500))
  }
  throw new Error(t("computer.remoteFileFailed"))
}

function signalFile(id) {
  rfb?.clipboardPasteFrom(`STUPIDIT FILE ${id}`)
}

async function sendFile(event) {
  const file = event.target.files?.[0]
  event.target.value = ""
  if (!file || !rfb || fileBusy.value) return
  if (file.size > 32 * 1024 * 1024) {
    fileNote.value = t("computer.remoteFileBig")
    return
  }
  fileBusy.value = true
  fileNote.value = t("computer.remoteFileSending")
  try {
    const body = new FormData()
    body.append("file", file)
    body.append("folder", folder.value)
    const created = await apiForm(`/api/remote/sessions/${sessionId}/transfers/`, body)
    signalFile(created.id)
    const done = await waitTransfer(created.id)
    fileNote.value = done.state === "done"
      ? (done.message || t("computer.remoteFileSent", { folder: folderLabel(done.folder) }))
      : (done.message || t("computer.remoteFileFailed"))
  } catch (err) {
    fileNote.value = err.message
  } finally {
    fileBusy.value = false
  }
}

async function refreshFiles() {
  if (!rfb || fileBusy.value) return
  fileBusy.value = true
  fileNote.value = t("computer.remoteFileSending")
  filesOpen.value = true
  try {
    const created = await api(`/api/remote/sessions/${sessionId}/transfers/`, {
      method: "POST",
      body: { kind: "list", folder: folder.value },
    })
    signalFile(created.id)
    const done = await waitTransfer(created.id)
    if (done.state === "failed") throw new Error(done.message || t("computer.remoteFileFailed"))
    remoteFiles.value = done.files || []
    fileNote.value = remoteFiles.value.length ? "" : t("computer.remoteFileEmpty")
  } catch (err) {
    fileNote.value = err.message
  } finally {
    fileBusy.value = false
  }
}

async function fetchFile(name) {
  if (!rfb || fileBusy.value) return
  fileBusy.value = true
  fileNote.value = t("computer.remoteFileSending")
  try {
    const created = await api(`/api/remote/sessions/${sessionId}/transfers/`, {
      method: "POST",
      body: { kind: "pull", folder: folder.value, name },
    })
    signalFile(created.id)
    const done = await waitTransfer(created.id)
    if (done.state !== "ready") throw new Error(done.message || t("computer.remoteFileFailed"))
    const result = await apiBlob(`/api/remote/sessions/${sessionId}/transfers/${created.id}/download/`)
    const url = URL.createObjectURL(result.blob)
    const link = document.createElement("a")
    link.href = url
    link.download = result.name || name
    link.click()
    URL.revokeObjectURL(url)
    fileNote.value = ""
  } catch (err) {
    fileNote.value = err.message
  } finally {
    fileBusy.value = false
  }
}

async function poll() {
  const session = await api(`/api/remote/sessions/${sessionId}/`)
  if (session.state === "accepted" || session.state === "active") {
    clearInterval(timer)
    timer = 0
    await connect()
    return
  }
  if (session.state === "rejected") {
    clearInterval(timer)
    status.value = t("computer.remoteRejected")
    failed.value = true
  } else if (session.state === "expired" || session.state === "ended") {
    clearInterval(timer)
    status.value = t("computer.remoteEnded")
    failed.value = true
  }
}

async function start() {
  try {
    const session = await api("/api/remote/sessions/", { method: "POST", body: { computer: props.computerId } })
    sessionId = session.id
    await poll()
    if (!failed.value && !rfb) timer = setInterval(() => { poll().catch(showError) }, 1000)
  } catch (err) {
    showError(err)
  }
}

function showError(err) {
  failed.value = true
  status.value = err.message || t("computer.remoteEnded")
  clearInterval(timer)
}

function syncFullscreen() {
  const element = panel.value
  fullscreen.value = document.fullscreenElement === element || element?.classList.contains("is-fill")
}

function leaveFill() {
  panel.value?.classList.remove("is-fill")
  syncFullscreen()
}

async function toggleFullscreen() {
  const element = panel.value
  if (!element) return
  if (document.fullscreenElement === element) {
    await document.exitFullscreen()
    return
  }
  if (element.classList.contains("is-fill")) {
    leaveFill()
    return
  }
  try {
    await element.requestFullscreen()
  } catch {
    element.classList.add("is-fill")
    syncFullscreen()
  }
}

function onKey(event) {
  if (event.key === "Escape") leaveFill()
}

async function shutdown() {
  if (closed) return
  closed = true
  clearInterval(timer)
  leaveFill()
  if (document.fullscreenElement === panel.value) {
    try {
      await document.exitFullscreen()
    } catch {
      // 浏览器可能已经退出全屏
    }
  }
  if (rfb) {
    rfb.disconnect()
    rfb = null
  }
  if (sessionId) {
    try {
      await api(`/api/remote/sessions/${sessionId}/end/`, { method: "POST" })
    } catch {
      // 会话可能已经结束
    }
  }
}

function requestClose() {
  shutdown()
  emit("close")
}

onMounted(() => {
  document.addEventListener("fullscreenchange", syncFullscreen)
  document.addEventListener("keydown", onKey)
})
onBeforeUnmount(() => {
  document.removeEventListener("fullscreenchange", syncFullscreen)
  document.removeEventListener("keydown", onKey)
  shutdown()
})
start()
</script>

<template>
  <div class="remote-layer">
    <section ref="panel" class="remote-panel">
      <div class="remote-bar">
        <div>
          <strong>{{ hostname }}</strong>
          <div>{{ status }}</div>
        </div>
        <div class="remote-actions">
          <select v-model="folder" :disabled="!linked || fileBusy">
            <option value="desktop">{{ t("computer.remoteFolderDesktop") }}</option>
            <option value="documents">{{ t("computer.remoteFolderDocuments") }}</option>
            <option value="downloads">{{ t("computer.remoteFolderDownloads") }}</option>
          </select>
          <button type="button" class="btn btn-ghost" :disabled="!linked || fileBusy" @click="picker?.click()">
            {{ t("computer.remoteSend") }}
          </button>
          <button type="button" class="btn btn-ghost" :disabled="!linked || fileBusy" @click="refreshFiles">
            {{ t("computer.remoteFetch") }}
          </button>
          <input ref="picker" type="file" hidden @change="sendFile" />
          <button v-if="screenCount > 1" type="button" class="btn btn-ghost" @click="nextScreen">
            {{ t("computer.remoteScreen", { current: screenCurrent, count: screenCount }) }}
          </button>
          <button type="button" class="btn btn-ghost" @click="toggleFullscreen">
            {{ fullscreen ? t("computer.remoteExitFullscreen") : t("computer.remoteFullscreen") }}
          </button>
          <button type="button" class="btn" @click="requestClose">{{ t("computer.remoteClose") }}</button>
        </div>
      </div>
      <form class="remote-uac" @submit.prevent="submitUac">
        <input v-model="adminUser" autocomplete="off" :placeholder="t('computer.remoteAdminUser')" />
        <input v-model="adminPassword" type="password" autocomplete="new-password" :placeholder="t('computer.remoteAdminPassword')" />
        <button type="submit" class="btn btn-ghost" :disabled="!adminUser.trim() || !adminPassword">{{ t("computer.remoteUacSubmit") }}</button>
      </form>
      <div v-if="filesOpen" class="remote-files">
        <p v-if="remoteFiles.length === 0" class="muted remote-file-note">{{ fileNote || t("computer.remoteFileEmpty") }}</p>
        <ul v-else class="remote-file-list">
          <li v-for="item in remoteFiles" :key="item.name">
            <span>{{ item.name }} <span class="muted">{{ formatSize(item.size) }}</span></span>
            <button type="button" class="btn-text" :disabled="fileBusy" @click="fetchFile(item.name)">{{ t("computer.remoteFetch") }}</button>
          </li>
        </ul>
        <p v-if="fileNote && remoteFiles.length" class="muted remote-file-note">{{ fileNote }}</p>
      </div>
      <p v-else-if="fileNote" class="muted remote-file-note">{{ fileNote }}</p>
      <div ref="screen" class="remote-screen"></div>
    </section>
  </div>
</template>
