<script setup lang="ts">
import type { DropdownMenuItem } from '@nuxt/ui'
import { useToast } from '@nuxt/ui/composables'
import { computed } from 'vue'
import { useI18n } from 'vue-i18n'
import { messageOf } from '../../lib/errors'
import { rate } from '../../lib/format'
import { useSettings } from '../../stores/settings'

// The speed limit of all transfers together, changed at once; one that isn't among these is set in the settings
const settings = useSettings()
const toast = useToast()
const { t } = useI18n()

const presets = [0, 1, 2, 5, 10, 25, 50].map((megabytes) => megabytes * 1_000_000)
const limit = computed(() => settings.current?.maxBytesPerSecond ?? 0)
const textOf = (bytesPerSecond: number) => (bytesPerSecond > 0 ? rate(bytesPerSecond) : t('transfers.speed.unlimited'))
const items = computed<DropdownMenuItem[][]>(() => [
  [...new Set([...presets, limit.value])]
    .sort((a, b) => a - b)
    .map((value) => ({ label: textOf(value), type: 'checkbox' as const, checked: value === limit.value, onUpdateChecked: () => void change(value) })),
  [{ label: t('transfers.speed.another'), icon: 'i-lucide-settings', to: '/settings/transfers' }],
])

async function change(maxBytesPerSecond: number): Promise<void> {
  if (!settings.current || maxBytesPerSecond === limit.value) return
  try {
    await settings.save({ ...settings.current, maxBytesPerSecond })
  } catch (error) {
    toast.add({ color: 'error', icon: 'i-lucide-circle-x', title: t('transfers.speed.failed'), description: messageOf(error) })
  }
}
</script>

<template>
  <UDropdownMenu :items="items" :content="{ align: 'end' }">
    <AppButton kind="secondary" trailing-icon="i-lucide-chevron-down" :disabled="!settings.current" data-testid="speed-limit">
      <span class="limit__name">{{ t('transfers.speed.limit') }}</span> <bdi>{{ textOf(limit) }}</bdi>
    </AppButton>
  </UDropdownMenu>
</template>

<style scoped>
.limit__name {
  color: var(--color-text-muted);
  font-weight: var(--weight-regular);
}
</style>
