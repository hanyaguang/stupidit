import { t } from "./locale"

const SILENT_FIELDS = new Set([
  "company_code",
  "detail",
  "non_field_errors",
  "old_password",
  "new_password",
  "confirm_password",
])

function flatten(value) {
  const sep = t("common.list")
  if (Array.isArray(value)) return value.map(flatten).filter(Boolean).join(sep)
  if (value && typeof value === "object") return Object.values(value).map(flatten).filter(Boolean).join(sep)
  return value == null ? "" : String(value)
}

function fieldLabel(key) {
  if (SILENT_FIELDS.has(key)) return ""
  const id = `field.${key}`
  const label = t(id)
  return label === id ? "" : label
}

export function formatError(data) {
  if (!data || typeof data !== "object") return t("error.request")
  const parts = Object.entries(data).map(([key, value]) => {
    const text = flatten(value)
    if (!text) return ""
    const label = fieldLabel(key)
    return label ? `${label}${t("common.colon")}${text}` : text
  }).filter(Boolean)
  return parts.join(t("common.parts")) || t("error.request")
}

const TOKEN_KEY = "stupidit-token"
let onUnauthorized = () => {}

export function getToken() {
  return localStorage.getItem(TOKEN_KEY) || ""
}

export function setToken(token) {
  localStorage.setItem(TOKEN_KEY, token)
}

export function clearToken() {
  localStorage.removeItem(TOKEN_KEY)
}

export function setUnauthorizedHandler(handler) {
  onUnauthorized = handler
}

export async function api(path, { method = "GET", body, auth = true } = {}) {
  const options = { method, headers: {} }
  const token = getToken()
  if (auth && token) options.headers.Authorization = `Token ${token}`
  if (body !== undefined) {
    options.headers["Content-Type"] = "application/json"
    options.body = JSON.stringify(body)
  }
  let response
  try {
    response = await fetch(path, options)
  } catch {
    throw new Error(t("error.offline"))
  }
  if (response.status === 204) return null
  const data = await response.json().catch(() => ({}))
  if (response.status === 401) {
    clearToken()
    onUnauthorized()
  }
  if (!response.ok) throw new Error(formatError(data))
  return data
}

export async function apiForm(path, body) {
  const options = { method: "POST", headers: {}, body }
  const token = getToken()
  if (token) options.headers.Authorization = `Token ${token}`
  let response
  try {
    response = await fetch(path, options)
  } catch {
    throw new Error(t("error.offline"))
  }
  const data = await response.json().catch(() => ({}))
  if (response.status === 401) {
    clearToken()
    onUnauthorized()
  }
  if (!response.ok) throw new Error(formatError(data))
  return data
}

export async function apiBlob(path) {
  const options = { headers: {} }
  const token = getToken()
  if (token) options.headers.Authorization = `Token ${token}`
  let response
  try {
    response = await fetch(path, options)
  } catch {
    throw new Error(t("error.offline"))
  }
  if (response.status === 401) {
    clearToken()
    onUnauthorized()
  }
  if (!response.ok) {
    const data = await response.json().catch(() => ({}))
    throw new Error(formatError(data))
  }
  const blob = await response.blob()
  const header = response.headers.get("Content-Disposition") || ""
  const match = /filename\*=UTF-8''([^;]+)/.exec(header)
  const name = match ? decodeURIComponent(match[1]) : "download"
  return { blob, name }
}

export function closedStatus(dateText, openText, closedText) {
  if (!dateText) return { text: openText, on: true }
  return { text: closedText, on: false }
}
