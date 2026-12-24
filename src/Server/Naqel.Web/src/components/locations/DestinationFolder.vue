<script setup lang="ts">
import { computed, ref, watch } from 'vue'
import { useI18n } from 'vue-i18n'
import { cleanFolder, destinationIn, placeOf } from '../../lib/destinations'
import FolderDialog from './FolderDialog.vue'

// The folder of a location a destination names, typed, or found in a dialog, beside the choice of the location; nothing
// for a destination that isn't in one. A folder needn't be there yet: it's made when something is saved in it.
const destination = defineModel<string | null | undefined>({ required: true })
const { t } = useI18n()

const place = computed(() => placeOf(destination.value))
const text = ref('')
// What's typed stays as typed while it means the folder the destination has
watch(
  () => place.value?.folder,
  (folder = '') => {
    if (cleanFolder(text.value) !== folder) text.value = folder
  },
  { immediate: true },
)
function set(folder: string): void {
  if (place.value) destination.value = destinationIn(place.value.name, folder)
}
const choosing = ref(false)
</script>

<template>
  <UFormField v-if="place" :label="t('locations.folder.label')" data-testid="destination-folder">
    <div class="folder">
      <UInput v-model="text" dir="auto" icon="i-lucide-folder" autocomplete="off" :placeholder="t('locations.folder.none')" class="folder__path" @update:model-value="set(text)" @blur="text = place?.folder ?? ''" />
      <AppButton kind="secondary" icon="i-lucide-folder-search" :aria-label="t('locations.folder.choose')" :title="t('locations.folder.choose')" @click="choosing = true" />
    </div>
    <FolderDialog v-model:open="choosing" :location="place.name" :folder="place.folder" @choose="set" />
  </UFormField>
</template>

<style scoped>
.folder {
  display: flex;
  gap: var(--space-2);
}
.folder__path {
  flex: 1;
  min-width: 0;
}
</style>
