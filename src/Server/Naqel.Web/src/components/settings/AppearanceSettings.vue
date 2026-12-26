<script setup lang="ts">
import { useToast } from '@nuxt/ui/composables'
import { computed } from 'vue'
import { useI18n } from 'vue-i18n'
import FieldGroup from '../common/FieldGroup.vue'
import { useAppearance } from '../../composables/useAppearance'
import type { Scheme } from '../../lib/appearance'
import { messageOf } from '../../lib/errors'

// Light, dark or as the system is: Naqel's setting, so the choice shows in every browser and the desktop app's window,
// at once
const { scheme, ready, choose } = useAppearance()
const toast = useToast()
const { t } = useI18n()

const schemes = computed<{ value: Scheme; label: string; icon: string }[]>(() => [
  { value: 'System', label: t('appearance.system'), icon: 'i-lucide-monitor' },
  { value: 'Light', label: t('appearance.light'), icon: 'i-lucide-sun' },
  { value: 'Dark', label: t('appearance.dark'), icon: 'i-lucide-moon' },
])

async function pick(scheme: Scheme): Promise<void> {
  try {
    await choose(scheme)
  } catch (error) {
    toast.add({ color: 'error', icon: 'i-lucide-circle-x', title: t('appearance.failed'), description: messageOf(error) })
  }
}
</script>

<template>
  <USkeleton v-if="!ready" class="h-9 w-full" aria-busy="true" :aria-label="t('appearance.loading')" />
  <FieldGroup v-else layout="rows" data-testid="appearance">
    <UFormField class="field" :label="t('appearance.scheme')">
      <URadioGroup :model-value="scheme" :items="schemes" :aria-label="t('appearance.scheme')" orientation="horizontal" variant="card" indicator="hidden" :ui="{ item: 'flex-1 min-w-24' }" @update:model-value="(value) => pick(value as Scheme)" />
    </UFormField>
  </FieldGroup>
</template>
