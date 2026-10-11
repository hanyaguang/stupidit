<script setup>
import { computed } from "vue"
import { t } from "@/locale"

const props = defineProps({
  options: { type: Array, default: () => [] },
  modelValue: { type: Array, default: () => [] },
  emptyText: { type: String, default: "" },
})
const empty = computed(() => props.emptyText || t("check.empty"))
const emit = defineEmits(["update:modelValue"])

function checked(id) {
  return props.modelValue.map(Number).includes(Number(id))
}

function toggle(id) {
  const current = props.modelValue.map(Number)
  const next = checked(id) ? current.filter((item) => item !== Number(id)) : [...current, Number(id)]
  emit("update:modelValue", next)
}
</script>

<template>
  <div class="checks">
    <p v-if="options.length === 0" class="muted">{{ empty }}</p>
    <label v-for="option in options" :key="option.id" class="check-item">
      <input type="checkbox" :checked="checked(option.id)" @change="toggle(option.id)" />
      <span>{{ option.label }}</span>
    </label>
  </div>
</template>
