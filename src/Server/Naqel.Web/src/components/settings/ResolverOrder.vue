<script setup lang="ts">
import { useToast } from '@nuxt/ui/composables'
import { computed, ref } from 'vue'
import { useI18n } from 'vue-i18n'
import { NaqelError } from '../../api/client'
import { movedOrder } from '../../lib/resolvers'
import { useResolvers } from '../../stores/resolvers'
import { useSettings } from '../../stores/settings'

// The resolvers in the order a transfer goes to the first that takes its link while none is chosen for it: moved up and down,
// saved at once. Parts: part-entries, part-entry.
const resolvers = useResolvers()
const settings = useSettings()
const toast = useToast()
const { t } = useI18n()

const names = computed(() => resolvers.all.map((each) => each.name))
const saving = ref(false)
async function move(name: string, by: -1 | 1): Promise<void> {
  if (!settings.current) return
  saving.value = true
  try {
    await settings.save({ ...settings.current, resolverOrder: movedOrder(settings.current.resolverOrder, names.value, name, by) })
  } catch (error) {
    toast.add({ color: 'error', icon: 'i-lucide-circle-x', title: t('settings.resolvers.failed'), description: error instanceof NaqelError ? error.message : String(error) })
  } finally {
    saving.value = false
  }
}
</script>

<template>
  <USkeleton v-if="!settings.current || names.length === 0" class="h-24 w-full" />
  <ol v-else class="resolvers part-entries" data-testid="resolver-order">
    <li v-for="(name, index) in names" :key="name" class="resolver part-entry" :data-resolver="name">
      <span class="resolver__place tabular">{{ index + 1 }}</span>
      <span class="resolver__title">{{ resolvers.titleOf(name) }}</span>
      <AppButton kind="quiet" size="sm" icon="i-lucide-arrow-up" :disabled="index === 0 || saving" :aria-label="t('settings.resolvers.up', { resolver: resolvers.titleOf(name) })" @click="move(name, -1)" />
      <AppButton kind="quiet" size="sm" icon="i-lucide-arrow-down" :disabled="index === names.length - 1 || saving" :aria-label="t('settings.resolvers.down', { resolver: resolvers.titleOf(name) })" @click="move(name, 1)" />
    </li>
  </ol>
</template>

<style scoped>
.resolvers {
  display: flex;
  flex-direction: column;
  margin: 0;
  padding: 0;
  border: var(--line-thin) solid var(--color-border);
  border-radius: var(--radius-md);
  list-style: none;
}
.resolver {
  display: flex;
  align-items: center;
  gap: var(--space-3);
  padding: var(--space-2) var(--space-3);
}
.resolver + .resolver {
  border-top: var(--line-thin) solid var(--color-border);
}
.resolver__place {
  color: var(--color-text-muted);
  font-size: var(--text-sm);
}
.resolver__title {
  flex: 1;
  min-width: 0;
  overflow-wrap: anywhere;
}
</style>
