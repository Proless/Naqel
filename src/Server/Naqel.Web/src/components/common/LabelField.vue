<script setup lang="ts">
import { computed, ref } from 'vue'
import { useI18n } from 'vue-i18n'
import { labelsOf } from '../../lib/jobs'
import { useSettings } from '../../stores/settings'
import { useTransfers } from '../../stores/transfers'

// Labels, typed or chosen from those other transfers and the rules have, so none is typed twice: a few below the field, those
// with what's typed in them once something is
defineOptions({ inheritAttrs: false })
const labels = defineModel<string[]>({ required: true })
const transfers = useTransfers()
const settings = useSettings()
const { t } = useI18n()
const MOST = 8

const typed = ref('')
const root = ref<HTMLElement>()
// Progress changes the transfers many times a second, but seldom their labels
const known = computed<string[]>((before) => {
  const now = [...new Set([...labelsOf(transfers.all), ...(settings.current?.rules ?? []).flatMap((rule) => rule.labels)])]
  return before && before.join('\n') === now.join('\n') ? before : now
})
const offered = computed(() => {
  const part = typed.value.trim().toLocaleLowerCase()
  return known.value.filter((label) => !labels.value.includes(label) && label.toLocaleLowerCase().includes(part)).slice(0, MOST)
})

function add(label: string): void {
  labels.value = [...labels.value, label]
  // What was typed to find it isn't one itself
  const input = root.value?.querySelector('input')
  if (input) input.value = ''
  typed.value = ''
}
</script>

<template>
  <div ref="root" class="label-field">
    <UInputTags
      v-bind="$attrs"
      v-model="labels"
      dir="auto"
      add-on-blur
      :placeholder="labels.length === 0 ? t('transfers.details.addLabel') : undefined"
      class="w-full"
      @input="typed = ($event.target as HTMLInputElement).value"
      @update:model-value="typed = ''"
    />
    <!-- Pressing one leaves the field its focus, as what's typed would become a label otherwise -->
    <div v-if="offered.length > 0" class="label-field__known" data-testid="known-labels" @mousedown.prevent>
      <AppButton v-for="label in offered" :key="label" kind="secondary" size="xs" icon="i-lucide-plus" @click="add(label)"><bdi>{{ label }}</bdi></AppButton>
    </div>
  </div>
</template>

<style scoped>
/* What's beside it stays at its place as it grows, such as the button that's just being pressed */
.label-field {
  flex: 1;
  min-width: 0;
}
.label-field__known {
  display: flex;
  flex-wrap: wrap;
  gap: var(--space-2);
  margin-top: var(--space-2);
}
</style>
