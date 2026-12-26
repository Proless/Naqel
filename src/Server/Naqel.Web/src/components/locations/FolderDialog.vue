<script setup lang="ts">
import { computed, ref, watch } from 'vue'
import { useI18n } from 'vue-i18n'
import { cleanFolder, recentFolders } from '../../lib/destinations'
import { useTransfers } from '../../stores/transfers'
import LocationBrowser from './LocationBrowser.vue'

// Finds a folder of a location to save to: one of those transfers saved to before, one opened below, or a new one, which
// is only named here and made when something is saved in it, as every kind of storage does. A name typed and not added
// yet is meant too.
const open = defineModel<boolean>('open', { default: false })
const props = defineProps<{ location: string; folder: string }>()
const emit = defineEmits<{ choose: [folder: string] }>()
const transfers = useTransfers()
const { t } = useI18n()

const path = ref('')
const name = ref('')
watch(open, (isOpen) => {
  if (!isOpen) return
  path.value = props.folder
  name.value = ''
}, { immediate: true })

const recent = computed(() => (open.value ? recentFolders(transfers.all, props.location) : []))
const added = computed(() => cleanFolder(name.value))
const withAdded = () => [path.value, added.value].filter(Boolean).join('/')
function add(): void {
  if (!added.value) return
  path.value = withAdded()
  name.value = ''
}
function choose(folder: string): void {
  emit('choose', folder)
  open.value = false
}
</script>

<template>
  <AppDialog v-model:open="open" :title="t('locations.folder.title', { location })">
    <template #body>
      <div class="finder" data-testid="folder-dialog">
        <div v-if="recent.length > 0" class="finder__recent" role="group" :aria-label="t('locations.folder.recent')">
          <span class="finder__label">{{ t('locations.folder.recent') }}</span>
          <AppButton v-for="folder in recent" :key="folder" kind="secondary" size="xs" icon="i-lucide-history" @click="choose(folder)"><bdi>{{ folder }}</bdi></AppButton>
        </div>
        <LocationBrowser v-model:path="path" :location="location" folders-only />
        <form novalidate @submit.prevent.stop="add">
          <UFormField :label="t('locations.folder.new')">
            <div class="finder__new">
              <UInput v-model="name" dir="auto" autocomplete="off" :placeholder="t('locations.folder.newPlaceholder')" class="finder__name" />
              <AppButton type="submit" kind="secondary" icon="i-lucide-folder-plus" :disabled="!added">{{ t('locations.folder.add') }}</AppButton>
            </div>
          </UFormField>
        </form>
      </div>
    </template>
    <template #footer>
      <div class="finder__actions">
        <AppButton kind="secondary" @click="open = false">{{ t('common.cancel') }}</AppButton>
        <AppButton icon="i-lucide-folder-check" @click="choose(withAdded())">{{ t('locations.folder.use') }}</AppButton>
      </div>
    </template>
  </AppDialog>
</template>

<style scoped>
.finder {
  display: flex;
  flex-direction: column;
  gap: var(--space-4);
}
.finder__recent {
  display: flex;
  flex-wrap: wrap;
  align-items: center;
  gap: var(--space-2);
}
.finder__label {
  color: var(--color-text-muted);
  font-size: var(--text-xs);
}
.finder__new {
  display: flex;
  gap: var(--space-2);
}
.finder__name {
  flex: 1;
  min-width: 0;
}
.finder__actions {
  display: flex;
  flex-wrap: wrap;
  justify-content: flex-end;
  gap: var(--space-2);
  width: 100%;
}
</style>
