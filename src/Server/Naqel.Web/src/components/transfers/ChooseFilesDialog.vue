<script setup lang="ts">
import { computed, reactive, ref, watch } from 'vue'
import { useI18n } from 'vue-i18n'
import type { PickedItem } from '../../lib/files'
import { iconOf, type LocationInfo } from '../../lib/locations'
import { useLocations } from '../../stores/locations'
import LocationBrowser from '../locations/LocationBrowser.vue'
import LocationDialog from '../locations/LocationDialog.vue'

// Chooses files and folders to transfer, in one location or several: what's chosen stays while others are looked through
const open = defineModel<boolean>('open', { default: false })
const emit = defineEmits<{ choose: [items: PickedItem[]] }>()
const locations = useLocations()
const { t } = useI18n()

const NEW = '__new__'
const sources = computed(() => [
  ...locations.all.filter((location) => location.available).map((location) => ({ label: location.title, value: location.name, icon: iconOf(location) })),
  { label: t('transfers.adding.newLocation'), value: NEW, icon: 'i-lucide-folder-plus' },
])
const making = ref(false)
// The first there is, until another is chosen
const chosen = ref<string | undefined>()
const source = computed({
  get: () => chosen.value ?? locations.all.find((location) => location.available)?.name,
  set(value: string | undefined) {
    if (value === NEW) making.value = true
    else chosen.value = value
  },
})
const icon = computed(() => sources.value.find(({ value }) => value === source.value)?.icon)

const picked = reactive(new Map<string, PickedItem>())
const uris = computed(() => new Set(picked.keys()))
watch(open, () => picked.clear())
function toggle(item: PickedItem, on: boolean): void {
  if (on) picked.set(item.uri, item)
  else picked.delete(item.uri)
}
function choose(): void {
  emit('choose', [...picked.values()])
  open.value = false
}
</script>

<template>
  <AppDialog v-model:open="open" size="lg" :title="t('transfers.adding.chooseFiles')">
    <template #body>
      <div class="choose" data-testid="choose-files">
        <UFormField :label="t('transfers.filter.location')">
          <USelect v-model="source" :items="sources" :icon="icon" :placeholder="t('transfers.adding.chooseLocation')" class="w-full" />
        </UFormField>
        <LocationBrowser v-if="source" :location="source" :picked="uris" @toggle="toggle" />
        <LocationDialog v-model:open="making" @added="(location: LocationInfo) => (chosen = location.name)" />
      </div>
    </template>
    <template #footer>
      <div class="choose__actions">
        <span class="choose__count" role="status">{{ picked.size > 0 ? t('transfers.adding.chosen', { count: picked.size }) : '' }}</span>
        <AppButton kind="secondary" @click="open = false">{{ t('common.cancel') }}</AppButton>
        <AppButton :disabled="picked.size === 0" @click="choose">{{ t('transfers.adding.choose') }}</AppButton>
      </div>
    </template>
  </AppDialog>
</template>

<style scoped>
.choose {
  display: flex;
  flex-direction: column;
  gap: var(--space-4);
}
.choose__actions {
  display: flex;
  align-items: center;
  gap: var(--space-2);
  width: 100%;
}
.choose__count {
  flex: 1;
  color: var(--color-text-muted);
  font-size: var(--text-sm);
}
</style>
