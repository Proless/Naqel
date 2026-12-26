<script setup lang="ts">
import { useToast } from '@nuxt/ui/composables'
import { computed, ref } from 'vue'
import { useI18n } from 'vue-i18n'
import PageSheet from '../common/PageSheet.vue'
import SmallRow from '../common/SmallRow.vue'
import { movedOrder } from '../../lib/resolvers'
import { messageOf } from '../../lib/errors'
import { useResolvers } from '../../stores/resolvers'
import { useSettings } from '../../stores/settings'

// The resolvers in the order a transfer goes to the first that takes its link while none is chosen for it: moved up and down,
// saved at once. A sheet of the page.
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
    toast.add({ color: 'error', icon: 'i-lucide-circle-x', title: t('settings.resolvers.failed'), description: messageOf(error) })
  } finally {
    saving.value = false
  }
}
</script>

<template>
  <PageSheet id="resolvers" :title="t('settings.resolvers.title')" :description="t('settings.resolvers.description')">
    <div v-if="!settings.current || names.length === 0" class="loading"><USkeleton class="h-10 w-full" /></div>
    <ol v-else data-testid="resolver-order">
      <SmallRow v-for="(name, index) in names" :key="name" :title="resolvers.titleOf(name)" :data-resolver="name">
        <template #lead><span class="text-sm">{{ index + 1 }}</span></template>
        <template #actions>
          <AppButton kind="quiet" icon="i-lucide-arrow-up" :disabled="index === 0 || saving" :aria-label="t('settings.resolvers.up', { resolver: resolvers.titleOf(name) })" @click="move(name, -1)" />
          <AppButton kind="quiet" icon="i-lucide-arrow-down" :disabled="index === names.length - 1 || saving" :aria-label="t('settings.resolvers.down', { resolver: resolvers.titleOf(name) })" @click="move(name, 1)" />
        </template>
      </SmallRow>
    </ol>
  </PageSheet>
</template>

<style scoped>
.loading {
  padding: var(--space-4);
}
</style>
