<script setup>
import { applyLocale, locale, t } from "@/locale"

defineProps({
  surface: { type: String, default: "side" },
})

function choose(id) {
  applyLocale(id)
}
</script>

<template>
  <div class="theme-switch" :class="surface" role="group" :aria-label="t('lang.label')">
    <button type="button" :class="{ on: locale === 'zh' }" @click="choose('zh')">中文</button>
    <button type="button" :class="{ on: locale === 'en' }" @click="choose('en')">EN</button>
  </div>
</template>

<style scoped>
.theme-switch {
  display: grid;
  grid-template-columns: 1fr 1fr;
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
