<script setup>
import { computed, onMounted, reactive, ref } from "vue"
import CheckList from "@/components/CheckList.vue"
import { api, closedStatus } from "@/api"
import { t } from "@/locale"

const firms = ref([])
const companies = ref([])
const employees = ref([])
const loading = ref(true)
const loadError = ref("")
const keyword = ref("")
const editor = ref("")
const saving = ref(false)
const error = ref("")

const firmForm = reactive({ id: null, name: "", code: "" })
const companyForm = reactive({ id: null, firm: "", companyoffice: "", companydepartment: "" })
const employeeForm = reactive({
  id: null,
  username: "",
  onboarddate: "",
  offboarddate: "",
  companyoffice: [],
  companydepartment: [],
})

const orgOptions = computed(() =>
  companies.value.map((item) => ({
    id: item.id,
    label: `${item.firm_name || item.companyname} / ${item.companyoffice} / ${item.companydepartment}`,
  })),
)

const filteredEmployees = computed(() => {
  const q = keyword.value.trim().toLowerCase()
  if (!q) return employees.value
  return employees.value.filter((item) =>
    [item.username, ...(item.offices || []), ...(item.departments || [])].join(" ").toLowerCase().includes(q),
  )
})

function statusOf(item) {
  return closedStatus(item.offboarddate, t("people.active"), t("people.inactive"))
}

async function load() {
  loading.value = true
  loadError.value = ""
  try {
    const [firmRows, companyRows, employeeRows] = await Promise.all([
      api("/api/firms/"),
      api("/api/companies/"),
      api("/api/employees/"),
    ])
    firms.value = firmRows
    companies.value = companyRows
    employees.value = employeeRows
  } catch (err) {
    loadError.value = err.message
  } finally {
    loading.value = false
  }
}

function openFirm(source) {
  Object.assign(firmForm, { id: null, name: "", code: "" }, source || {})
  editor.value = "firm"
  error.value = ""
}

function openCompany(source) {
  Object.assign(companyForm, { id: null, firm: "", companyoffice: "", companydepartment: "" }, source || {})
  editor.value = "company"
  error.value = ""
}

function openEmployee(source) {
  Object.assign(employeeForm, {
    id: null,
    username: "",
    onboarddate: "",
    offboarddate: "",
    companyoffice: [],
    companydepartment: [],
  })
  if (source) {
    Object.assign(employeeForm, {
      id: source.id,
      username: source.username,
      onboarddate: source.onboarddate,
      offboarddate: source.offboarddate || "",
      companyoffice: [...source.companyoffice],
      companydepartment: [...source.companydepartment],
    })
  }
  editor.value = "employee"
  error.value = ""
}

function cancel() {
  editor.value = ""
  error.value = ""
}

async function saveFirm() {
  saving.value = true
  error.value = ""
  const payload = { name: firmForm.name, code: firmForm.code }
  try {
    if (firmForm.id) await api(`/api/firms/${firmForm.id}/`, { method: "PATCH", body: payload })
    else await api("/api/firms/", { method: "POST", body: payload })
    editor.value = ""
    await load()
  } catch (err) {
    error.value = err.message
  } finally {
    saving.value = false
  }
}

async function saveCompany() {
  saving.value = true
  error.value = ""
  const payload = {
    firm: companyForm.firm === "" ? null : Number(companyForm.firm),
    companyoffice: companyForm.companyoffice,
    companydepartment: companyForm.companydepartment,
  }
  try {
    if (companyForm.id) await api(`/api/companies/${companyForm.id}/`, { method: "PATCH", body: payload })
    else await api("/api/companies/", { method: "POST", body: payload })
    editor.value = ""
    await load()
  } catch (err) {
    error.value = err.message
  } finally {
    saving.value = false
  }
}

async function saveEmployee() {
  saving.value = true
  error.value = ""
  const payload = {
    username: employeeForm.username,
    onboarddate: employeeForm.onboarddate,
    offboarddate: employeeForm.offboarddate || null,
    companyoffice: employeeForm.companyoffice.map(Number),
    companydepartment: employeeForm.companydepartment.map(Number),
  }
  try {
    if (employeeForm.id) await api(`/api/employees/${employeeForm.id}/`, { method: "PATCH", body: payload })
    else await api("/api/employees/", { method: "POST", body: payload })
    editor.value = ""
    await load()
  } catch (err) {
    error.value = err.message
  } finally {
    saving.value = false
  }
}

async function removeFirm(item) {
  if (!window.confirm(t("people.confirmFirm", { name: item.name }))) return
  try {
    await api(`/api/firms/${item.id}/`, { method: "DELETE" })
    if (firmForm.id === item.id) cancel()
    await load()
  } catch (err) {
    loadError.value = err.message
  }
}

async function removeCompany(item) {
  const label = `${item.firm_name || item.companyname} / ${item.companyoffice} / ${item.companydepartment}`
  if (!window.confirm(t("people.confirmOrg", { name: label }))) return
  try {
    await api(`/api/companies/${item.id}/`, { method: "DELETE" })
    if (companyForm.id === item.id) cancel()
    await load()
  } catch (err) {
    loadError.value = err.message
  }
}

async function removeEmployee(item) {
  if (!window.confirm(t("people.confirmStaff", { name: item.username }))) return
  try {
    await api(`/api/employees/${item.id}/`, { method: "DELETE" })
    if (employeeForm.id === item.id) cancel()
    await load()
  } catch (err) {
    loadError.value = err.message
  }
}

onMounted(load)
</script>

<template>
  <div>
    <header class="page-head">
      <div>
        <h3>{{ t("people.title") }}</h3>
        <p>{{ t("people.intro") }}</p>
      </div>
    </header>

    <p v-if="loadError" class="error">{{ loadError }}</p>
    <p v-else-if="loading" class="muted">{{ t("common.loading") }}</p>

    <section class="section">
      <header class="section-head">
        <div>
          <h3>{{ t("people.firms") }}</h3>
          <p>{{ t("people.firmHint") }}</p>
        </div>
        <button type="button" class="btn" @click="openFirm()">{{ t("people.addFirm") }}</button>
      </header>

      <form v-if="editor === 'firm'" class="panel" @submit.prevent="saveFirm">
        <div class="form-grid">
          <label class="field">{{ t("people.firmName") }}<input v-model="firmForm.name" required maxlength="64" /></label>
          <label class="field">{{ t("people.firmCode") }}<input v-model="firmForm.code" required maxlength="32" /></label>
        </div>
        <p v-if="error && editor === 'firm'" class="error">{{ error }}</p>
        <div class="form-actions">
          <button class="btn" :disabled="saving">{{ saving ? t("common.saving") : t("common.save") }}</button>
          <button type="button" class="btn-ghost" @click="cancel">{{ t("common.cancel") }}</button>
        </div>
      </form>

      <p v-if="!loading && firms.length === 0" class="muted">{{ t("people.noFirms") }}</p>
      <div v-else-if="!loading" class="table-wrap">
        <table>
          <thead>
            <tr>
              <th>{{ t("people.firmName") }}</th>
              <th>{{ t("people.firmCode") }}</th>
              <th>{{ t("common.actions") }}</th>
            </tr>
          </thead>
          <tbody>
            <tr v-for="item in firms" :key="item.id">
              <td>{{ item.name }}</td>
              <td>{{ item.code }}</td>
              <td class="row-actions">
                <button type="button" class="btn-text" @click="openFirm(item)">{{ t("common.edit") }}</button>
                <button type="button" class="btn-danger" @click="removeFirm(item)">{{ t("common.delete") }}</button>
              </td>
            </tr>
          </tbody>
        </table>
      </div>
    </section>

    <section class="section">
      <header class="section-head">
        <div>
          <h3>{{ t("people.staff") }}</h3>
          <p>{{ t("people.staffHint") }}</p>
        </div>
        <button type="button" class="btn" @click="openEmployee()">{{ t("people.addStaff") }}</button>
      </header>

      <form v-if="editor === 'employee'" class="panel" @submit.prevent="saveEmployee">
        <div class="form-grid">
          <label class="field">{{ t("people.personName") }}<input v-model="employeeForm.username" required maxlength="32" /></label>
          <label class="field">{{ t("people.joined") }}<input v-model="employeeForm.onboarddate" type="date" required /></label>
          <label class="field">{{ t("people.left") }}<input v-model="employeeForm.offboarddate" type="date" /></label>
          <div class="check-field span-2">
            {{ t("people.office") }}
            <CheckList v-model="employeeForm.companyoffice" :options="orgOptions" :empty-text="t('people.needOrg')" />
          </div>
          <div class="check-field span-2">
            {{ t("people.department") }}
            <CheckList v-model="employeeForm.companydepartment" :options="orgOptions" :empty-text="t('people.needOrg')" />
          </div>
        </div>
        <p v-if="error" class="error">{{ error }}</p>
        <div class="form-actions">
          <button class="btn" :disabled="saving">{{ saving ? t("common.saving") : t("common.save") }}</button>
          <button type="button" class="btn-ghost" @click="cancel">{{ t("common.cancel") }}</button>
        </div>
      </form>

      <div class="toolbar">
        <input v-model="keyword" type="search" :placeholder="t('people.search')" />
      </div>
      <p v-if="!loading && employees.length === 0" class="muted">{{ t("people.noStaff") }}</p>
      <p v-else-if="!loading && filteredEmployees.length === 0" class="muted">{{ t("people.noMatch") }}</p>
      <div v-else-if="!loading" class="table-wrap">
        <table>
          <thead>
            <tr>
              <th>{{ t("people.name") }}</th>
              <th>{{ t("common.status") }}</th>
              <th>{{ t("people.joined") }}</th>
              <th>{{ t("people.left") }}</th>
              <th>{{ t("people.office") }}</th>
              <th>{{ t("people.department") }}</th>
              <th>{{ t("common.actions") }}</th>
            </tr>
          </thead>
          <tbody>
            <tr v-for="item in filteredEmployees" :key="item.id">
              <td>{{ item.username }}</td>
              <td><span class="badge" :class="statusOf(item).on ? 'badge-on' : 'badge-off'">{{ statusOf(item).text }}</span></td>
              <td>{{ item.onboarddate }}</td>
              <td>{{ item.offboarddate || t("common.dash") }}</td>
              <td>{{ item.offices.join(t("common.nameSep")) || t("common.dash") }}</td>
              <td>{{ item.departments.join(t("common.nameSep")) || t("common.dash") }}</td>
              <td class="row-actions">
                <button type="button" class="btn-text" @click="openEmployee(item)">{{ t("common.edit") }}</button>
                <button type="button" class="btn-danger" @click="removeEmployee(item)">{{ t("common.delete") }}</button>
              </td>
            </tr>
          </tbody>
        </table>
      </div>
    </section>

    <section class="section">
      <header class="section-head">
        <div>
          <h3>{{ t("people.orgs") }}</h3>
          <p>{{ t("people.orgHint") }}</p>
        </div>
        <button type="button" class="btn" @click="openCompany()">{{ t("people.addOrg") }}</button>
      </header>

      <form v-if="editor === 'company'" class="panel" @submit.prevent="saveCompany">
        <div class="form-grid">
          <label class="field">{{ t("people.firm") }}
            <select v-model="companyForm.firm" required>
              <option value="">{{ t("common.choose") }}</option>
              <option v-for="firm in firms" :key="firm.id" :value="firm.id">{{ t("common.paren", { name: firm.name, extra: firm.code }) }}</option>
            </select>
          </label>
          <label class="field">{{ t("people.office") }}<input v-model="companyForm.companyoffice" required maxlength="32" /></label>
          <label class="field">{{ t("people.department") }}<input v-model="companyForm.companydepartment" required maxlength="32" /></label>
        </div>
        <p v-if="error" class="error">{{ error }}</p>
        <div class="form-actions">
          <button class="btn" :disabled="saving">{{ saving ? t("common.saving") : t("common.save") }}</button>
          <button type="button" class="btn-ghost" @click="cancel">{{ t("common.cancel") }}</button>
        </div>
      </form>

      <p v-if="!loading && companies.length === 0" class="muted">{{ t("people.noOrgs") }}</p>
      <div v-else-if="!loading" class="table-wrap">
        <table>
          <thead>
            <tr>
              <th>{{ t("people.firmName") }}</th>
              <th>{{ t("people.office") }}</th>
              <th>{{ t("people.department") }}</th>
              <th>{{ t("common.actions") }}</th>
            </tr>
          </thead>
          <tbody>
            <tr v-for="item in companies" :key="item.id">
              <td>{{ item.firm_name || item.companyname }}</td>
              <td>{{ item.companyoffice }}</td>
              <td>{{ item.companydepartment }}</td>
              <td class="row-actions">
                <button type="button" class="btn-text" @click="openCompany(item)">{{ t("common.edit") }}</button>
                <button type="button" class="btn-danger" @click="removeCompany(item)">{{ t("common.delete") }}</button>
              </td>
            </tr>
          </tbody>
        </table>
      </div>
    </section>
  </div>
</template>
