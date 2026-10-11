<script setup>
import { ref } from "vue"
import { t } from "@/locale"
import { applyTheme, getTheme } from "@/theme"

defineProps({
  surface: { type: String, default: "side" },
})

const theme = ref(getTheme())

function choose(id) {
  theme.value = applyTheme(id)
}
</script>

<template>
  <div class="theme-switch" :class="surface" role="group" :aria-label="t('theme.label')">
    <button type="button" :class="{ on: theme === 'ink' }" @click="choose('ink')">{{ t("theme.ink") }}</button>
    <button type="button" :class="{ on: theme === 'island' }" @click="choose('island')">{{ t("theme.island") }}</button>
    <button type="button" :class="{ on: theme === 'pixel' }" @click="choose('pixel')">{{ t("theme.pixel") }}</button>
  </div>
</template>

<style scoped>
.theme-switch {
  display: grid;
  grid-template-columns: 1fr 1fr 1fr;
  gap: 2px;
  padding: 3px;
  border-radius: 999px;
  background: var(--switch-track);
  border: 1px solid var(--switch-line);
}

button {
  height: 30px;
  border: none;
  border-radius: 999px;
  background: transparent;
  color: var(--switch-fg);
  font: inherit;
  font-size: 13px;
  font-weight: 650;
  cursor: pointer;
}

button.on {
  background: var(--switch-on-bg);
  color: var(--switch-on-fg);
}

.card {
  --switch-track: var(--paper);
  --switch-line: var(--line);
  --switch-fg: var(--muted);
  --switch-on-bg: var(--btn-bg);
  --switch-on-fg: var(--btn-fg);
}
</style>
