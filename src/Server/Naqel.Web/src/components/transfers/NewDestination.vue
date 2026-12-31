<script setup lang="ts">
import { computed, ref } from 'vue'
import { useI18n } from 'vue-i18n'
import { placeOf } from '../../lib/destinations'
import { bytes } from '../../lib/format'
import { placeText } from '../../lib/transfers'
import { iconOf, missingText, type LocationInfo } from '../../lib/locations'
import { useDesktop } from '../../stores/desktop'
import { useLocations } from '../../stores/locations'
import { RULES, UPLOAD_LINK, useNewTransfer } from '../../stores/new-transfer'
import LocationDialog from '../locations/LocationDialog.vue'

// Where New's transfers go: by the rules, where there are some, a location, with how much room it has, a folder of the computer
// in the desktop app, or a link to upload to; a location that isn't there yet is made then and there. In New's bar it's as
// high as the bar, its label above it
const props = defineProps<{ bar?: boolean }>()
const draft = useNewTransfer()
const locations = useLocations()
const desktop = useDesktop()
const { t } = useI18n()

interface Choice {
  label: string
  value: string
  icon: string
  free?: string
}
// What isn't a place itself, but gets one once it's chosen
const PICK = '__pick__'
const NEW = '__new__'

function choiceOf(location: LocationInfo): Choice {
  const details = locations.details[location.name]
  const available = details?.available
  return { label: location.title, value: location.uri, icon: iconOf(location), free: missingText(details)?.badge ?? (available == null ? undefined : t('locations.space.free', { free: bytes(available) })) }
}
// A destination in a location is chosen as the location, and its folder has a field of its own (DestinationFolder)
const now = computed(() => placeOf(draft.to)?.location ?? draft.to)
const choices = computed<Choice[]>(() => {
  const places = [...locations.all.filter((location) => location.available).map(choiceOf), ...draft.folders.map(({ path, uri }) => ({ label: path, value: uri, icon: 'i-lucide-monitor' }))]
  const known = !now.value || [RULES, UPLOAD_LINK].includes(now.value) || places.some(({ value }) => value === now.value)
  return [
    ...(draft.hasRules ? [{ label: t('transfers.adding.useRules'), value: RULES, icon: 'i-lucide-route' }] : []),
    ...places,
    // The default, a folder of the computer
    ...(known ? [] : [{ label: placeText(now.value!), value: now.value!, icon: 'i-lucide-monitor' }]),
    ...(desktop.available ? [{ label: t('transfers.adding.computerFolder'), value: PICK, icon: 'i-lucide-folder-search' }] : []),
    { label: t('transfers.adding.uploadLink'), value: UPLOAD_LINK, icon: 'i-lucide-link' },
    { label: t('transfers.adding.newLocation'), value: NEW, icon: 'i-lucide-folder-plus' },
  ]
})
const chosen = computed(() => choices.value.find(({ value }) => value === now.value))

const making = ref(false)
function choose(value: string): void {
  if (value === PICK) void pick()
  else if (value === NEW) making.value = true
  else draft.to = value
  // The link is typed in the panel
  if (value === UPLOAD_LINK && !draft.open) draft.start()
}
async function pick(): Promise<void> {
  const folder = await desktop.pickFolder(t('transfers.adding.pickFolder')).catch(() => null)
  if (!folder) return
  if (!draft.folders.some(({ uri }) => uri === folder.uri)) draft.folders = [...draft.folders, folder]
  draft.to = folder.uri
}
</script>

<template>
  <div class="new-to" :class="{ 'new-to--bar': props.bar }">
    <USelect
      :model-value="now"
      :items="choices"
      :icon="props.bar ? undefined : chosen?.icon"
      :placeholder="t('transfers.adding.chooseTo')"
      :aria-label="t('transfers.adding.to')"
      :variant="props.bar ? 'none' : undefined"
      :ui="{ content: 'min-w-fit', value: 'flex-1 min-w-0' }"
      data-testid="new-to"
      @update:model-value="(value) => choose(String(value))"
    >
      <template #default>
        <span class="new-to__now">
          <span v-if="props.bar" class="new-to__caption" aria-hidden="true">{{ t('transfers.adding.to') }}</span>
          <span class="new-to__value">
            <span v-if="chosen" class="new-to__name" dir="auto" :title="chosen.label">{{ chosen.label }}</span>
            <span v-else class="new-to__none">{{ t('transfers.adding.chooseTo') }}</span>
            <span v-if="chosen?.free" class="new-to__free">{{ chosen.free }}</span>
          </span>
        </span>
      </template>
      <template #item-trailing="{ item }">
        <span v-if="(item as Choice).free" class="new-to__free">{{ (item as Choice).free }}</span>
      </template>
    </USelect>
    <LocationDialog v-model:open="making" @added="(location: LocationInfo) => (draft.to = location.uri)" />
  </div>
</template>

<style scoped>
.new-to {
  display: flex;
  min-width: 0;
}
.new-to > :deep([role='combobox']) {
  width: 100%;
  min-width: 0;
}
.new-to--bar > :deep([role='combobox']) {
  padding-inline-start: var(--space-3);
  cursor: pointer;
}
.new-to--bar > :deep([role='combobox']:focus-visible) {
  outline: var(--line-medium) solid var(--color-accent);
  outline-offset: calc(-1 * var(--space-1-5));
}
.new-to__now {
  display: flex;
  flex-direction: column;
  gap: var(--space-0-5);
  min-width: 0;
  text-align: start;
}
.new-to__caption {
  color: var(--color-text-muted);
  font-size: var(--text-xs);
  font-weight: var(--weight-medium);
  line-height: var(--leading-tight);
}
.new-to__value {
  display: flex;
  align-items: baseline;
  justify-content: space-between;
  gap: var(--space-2);
  min-width: 0;
}
.new-to--bar .new-to__value {
  justify-content: flex-start;
}
.new-to__name {
  overflow: hidden;
  min-width: 0;
  color: var(--color-text);
  font-weight: var(--weight-medium);
  text-overflow: ellipsis;
  white-space: nowrap;
}
.new-to--bar .new-to__name {
  font-size: var(--text-base);
  font-weight: var(--weight-semibold);
}
.new-to__none {
  color: var(--color-text-subtle);
}
.new-to__free {
  flex: none;
  color: var(--color-text-muted);
  font-size: var(--text-xs);
  white-space: nowrap;
}
@container new-bar (max-width: 799px) {
  .new-to__now .new-to__free {
    display: none;
  }
}
</style>
