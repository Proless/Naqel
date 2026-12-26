<script setup lang="ts">
import { computed } from 'vue'
import { useI18n } from 'vue-i18n'
import { locationTitle } from '../../lib/locations'

// Where a folder is in its location: the location and each folder on the way, which open, and the folder itself.
const props = defineProps<{ location: string; path: string }>()
const emit = defineEmits<{ open: [path: string] }>()
const { t } = useI18n()

const steps = computed(() => {
  const parts = props.path ? props.path.split('/') : []
  return [{ label: locationTitle(props.location), path: '' }, ...parts.map((part, i) => ({ label: part, path: parts.slice(0, i + 1).join('/') }))]
})
</script>

<template>
  <nav class="trail" :aria-label="t('locations.browser.folder')">
    <template v-for="(step, i) in steps" :key="step.path">
      <span v-if="i > 0" aria-hidden="true" class="trail__separator">/</span>
      <AppButton v-if="i < steps.length - 1" kind="link" size="sm" class="p-0" @click="emit('open', step.path)"><bdi>{{ step.label }}</bdi></AppButton>
      <span v-else class="trail__here" aria-current="location"><bdi>{{ step.label }}</bdi></span>
    </template>
  </nav>
</template>

<style scoped>
.trail {
  display: flex;
  flex-wrap: wrap;
  align-items: center;
  gap: var(--space-1);
  min-width: 0;
  font-size: var(--text-sm);
  overflow-wrap: anywhere;
}
.trail__separator {
  color: var(--color-text-muted);
}
.trail__here {
  font-weight: var(--weight-semibold);
}
</style>
