<script setup lang="ts">
import { useI18n } from 'vue-i18n'
import { ref, watch } from 'vue'
import { NaqelError } from '../../api/client'
import type { PickedItem } from '../../lib/files'
import { bytes } from '../../lib/format'
import type { LocationItem } from '../../lib/locations'
import { useLocations } from '../../stores/locations'

// What's in a storage location, a folder at a time, to pick files and folders from: a folder's name opens it, its
// box picks it whole, and the path above goes back up. With foldersOnly, it's for finding a folder: only folders show,
// without boxes, and one that isn't there yet says so, as it's made when something is saved in it
const props = defineProps<{ location: string; picked?: ReadonlySet<string>; foldersOnly?: boolean }>()
const path = defineModel<string>('path', { default: '' })
const { t } = useI18n()
const emit = defineEmits<{ toggle: [item: PickedItem, picked: boolean] }>()
const locations = useLocations()

const items = ref<LocationItem[] | null>(null)
const problem = ref<string | null>(null)
const isNew = ref(false)

// Only the last folder asked for shows, however long each takes
async function look(): Promise<void> {
  const [location, folder] = [props.location, path.value]
  const current = () => location === props.location && folder === path.value
  items.value = null
  problem.value = null
  isNew.value = false
  try {
    const found = await locations.browse(location, folder)
    if (current()) items.value = props.foldersOnly ? found.filter((item) => item.isFolder) : found
  } catch (error) {
    if (!current()) return
    if (props.foldersOnly && folder && error instanceof NaqelError && error.code === 'NotFound') isNew.value = true
    else problem.value = error instanceof NaqelError ? error.message : String(error)
  }
}
watch(() => props.location, () => (path.value = ''))
watch([() => props.location, path], () => void look(), { immediate: true })

const trail = (folder: string) => {
  const parts = folder ? folder.split('/') : []
  return [{ label: props.location, path: '' }, ...parts.map((part, i) => ({ label: part, path: parts.slice(0, i + 1).join('/') }))]
}
</script>

<template>
  <div class="browser" data-testid="location-browser">
    <nav class="browser__trail" :aria-label="t('locations.browser.folder')">
      <template v-for="(step, i) in trail(path)" :key="step.path">
        <span v-if="i > 0" aria-hidden="true" class="browser__separator">/</span>
        <AppButton kind="link" v-if="i < trail(path).length - 1" size="xs" class="p-0" @click="path = step.path">{{ step.label }}</AppButton>
        <span v-else class="browser__here" aria-current="location">{{ step.label }}</span>
      </template>
    </nav>
    <p v-if="problem" class="browser__problem" role="alert">{{ problem }}</p>
    <p v-else-if="isNew" class="browser__empty">{{ t('locations.browser.newFolder') }}</p>
    <div v-else-if="items === null" class="browser__rows" aria-busy="true">
      <USkeleton v-for="n in 3" :key="n" class="h-6 m-2" />
    </div>
    <p v-else-if="items.length === 0" class="browser__empty">{{ foldersOnly ? t('locations.browser.noFolders') : t('locations.browser.empty') }}</p>
    <ul v-else class="browser__rows" :aria-label="t('locations.browser.in', { path: path || location })">
      <li v-for="item in items" :key="item.path" class="browser__row" :data-item="item.path">
        <UCheckbox
          v-if="!foldersOnly"
          :model-value="picked?.has(item.uri)"
          :aria-label="t('locations.browser.pick', { name: item.name })"
          @update:model-value="(value) => emit('toggle', { name: item.name, uri: item.uri, isFolder: item.isFolder }, value === true)"
        />
        <UIcon :name="item.isFolder ? 'i-lucide-folder' : 'i-lucide-file'" class="browser__icon" aria-hidden="true" />
        <AppButton kind="link" v-if="item.isFolder" class="browser__name p-0" @click="path = item.path">{{ item.name }}</AppButton>
        <span v-else class="browser__name">{{ item.name }}</span>
        <span v-if="item.size !== null" class="browser__size tabular">{{ bytes(item.size) }}</span>
      </li>
    </ul>
  </div>
</template>

<style scoped>
.browser {
  border: var(--line-thin) solid var(--color-border);
  border-radius: var(--radius-md);
  overflow: hidden;
}
.browser__trail {
  display: flex;
  flex-wrap: wrap;
  align-items: center;
  gap: var(--space-1);
  padding: var(--space-2) var(--space-3);
  border-bottom: var(--line-thin) solid var(--color-border);
  background: var(--color-surface-page);
  font-size: var(--text-xs);
}
.browser__separator {
  color: var(--color-text-muted);
}
.browser__here {
  font-weight: var(--weight-semibold);
}
.browser__rows {
  max-height: var(--picker-height);
  margin: 0;
  padding: 0;
  overflow-y: auto;
  list-style: none;
}
.browser__row {
  display: flex;
  align-items: center;
  gap: var(--space-2);
  padding: var(--space-1) var(--space-3);
  font-size: var(--text-sm);
}
.browser__row + .browser__row {
  border-top: var(--line-thin) solid var(--color-border);
}
.browser__icon {
  flex: none;
  color: var(--color-text-muted);
}
.browser__name {
  min-width: 0;
  overflow-wrap: anywhere;
}
.browser__size {
  margin-inline-start: auto;
  color: var(--color-text-muted);
  font-size: var(--text-xs);
}
.browser__problem,
.browser__empty {
  margin: 0;
  padding: var(--space-3);
  font-size: var(--text-sm);
}
.browser__problem {
  color: var(--color-danger);
}
.browser__empty {
  color: var(--color-text-muted);
}
</style>
