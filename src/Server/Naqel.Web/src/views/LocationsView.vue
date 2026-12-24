<script setup lang="ts">
import { useI18n } from 'vue-i18n'
import type { DropdownMenuItem } from '@nuxt/ui'
import { useToast } from '@nuxt/ui/composables'
import { computed, onMounted, ref, watch } from 'vue'
import { NaqelError } from '../api/client'
import ConfirmDialog from '../components/common/ConfirmDialog.vue'
import ItemList from '../components/common/ItemList.vue'
import ItemRow from '../components/common/ItemRow.vue'
import PageHeader from '../components/layout/PageHeader.vue'
import LocationDialog from '../components/locations/LocationDialog.vue'
import { copyText } from '../lib/clipboard'
import { placeOf } from '../lib/destinations'
import { useLocationTest } from '../composables/useLocationTest'
import { describeSettings, spaceText, type LocationInfo, type LocationSpace } from '../lib/locations'
import { useLocations } from '../stores/locations'
import { useServer } from '../stores/server'
import { useSettings } from '../stores/settings'

// The server's storage locations: the places transfers read from and save to, set up once by name, as the desktop's Locations
const locations = useLocations()
const server = useServer()
const settings = useSettings()
const toast = useToast()
const { t } = useI18n()
const tests = useLocationTest()

const error = ref<string | null>(null)
async function load(): Promise<void> {
  error.value = null
  try {
    await locations.load()
  } catch (failure) {
    error.value = failure instanceof NaqelError ? failure.message : String(failure)
  }
}
onMounted(load)

// How much room each available location has, asked again whenever they're listed; nothing shows where asking fails
const spaces = ref<Record<string, LocationSpace>>({})
watch(
  () => locations.all,
  (all) => {
    for (const location of all.filter((each) => each.available)) {
      locations
        .space(location.name)
        .then((space) => (spaces.value = { ...spaces.value, [location.name]: space }))
        .catch(() => undefined)
    }
  },
  { immediate: true },
)

const subtitle = computed(() =>
  locations.loaded && locations.all.length > 0 ? t('locations.count', { count: locations.all.length }) : undefined,
)
const kindTitle = (kind: string) => locations.titleOf(kind)

const adding = ref(false)
const editing = ref<LocationInfo | null>(null)
const editOpen = ref(false)
const removing = ref<LocationInfo | null>(null)
const removeOpen = ref(false)

// Where downloads go when they're added without saying, as Settings has it, maybe in a folder of it
const isDefault = (location: LocationInfo) => placeOf(server.defaultDestination)?.name === location.name
async function makeDefault(location: LocationInfo): Promise<void> {
  if (!settings.current) return
  try {
    await settings.save({ ...settings.current, defaultDestination: location.uri })
    toast.add({ color: 'success', icon: 'i-lucide-circle-check', title: t('locations.madeDefault', { name: location.name }) })
  } catch (failure) {
    toast.add({ color: 'error', icon: 'i-lucide-circle-x', title: t('locations.defaultFailed'), description: failure instanceof NaqelError ? failure.message : String(failure) })
  }
}

function menu(location: LocationInfo): DropdownMenuItem[] {
  return [
    ...(locations.kinds.some((kind) => kind.kind === location.kind)
      ? [
          {
            label: t('locations.edit'),
            icon: 'i-lucide-pencil',
            onSelect: () => {
              editing.value = location
              editOpen.value = true
            },
          },
        ]
      : []),
    ...(location.available ? [{ label: t('locations.test'), icon: 'i-lucide-plug-zap', disabled: tests.running.value, onSelect: () => void tests.test(location.name) }] : []),
    ...(isDefault(location) || !location.available
      ? []
      : [{ label: t('locations.makeDefault'), icon: 'i-lucide-star', onSelect: () => void makeDefault(location) }]),
    {
      label: t('locations.copyLink'),
      icon: 'i-lucide-copy',
      onSelect: async () => {
        await copyText(location.uri)
        toast.add({ color: 'success', icon: 'i-lucide-copy', title: t('transfers.linkCopied') })
      },
    },
    {
      label: t('locations.remove'),
      icon: 'i-lucide-trash-2',
      color: 'error',
      onSelect: () => {
        removing.value = location
        removeOpen.value = true
      },
    },
  ]
}
</script>

<template>
  <div class="page">
    <PageHeader :title="t('nav.locations')" :subtitle="subtitle">
      <AppButton icon="i-lucide-plus" size="lg" :disabled="!locations.loaded" @click="adding = true">{{ t('locations.new') }}</AppButton>
    </PageHeader>

    <ItemList :label="t('nav.locations')" :loaded="locations.loaded" :count="locations.all.length" :error="error" data-testid="locations" @retry="load">
      <ItemRow
        v-for="location in locations.all"
        :key="location.name"
        :icon="location.kind === 'folder' ? 'i-lucide-folder' : 'i-lucide-hard-drive'"
        :title="location.name"
        :muted="!location.available"
        :data-location="location.name"
      >
        <template #badges>
          <UBadge v-if="isDefault(location)" color="primary" variant="soft" class="rounded-full">{{ t('locations.default') }}</UBadge>
          <UBadge v-if="!location.available" color="warning" variant="soft" icon="i-lucide-triangle-alert" class="rounded-full">{{ t('locations.unavailable') }}</UBadge>
        </template>
        <span class="numeric">{{ location.uri }}</span>
        <span v-for="setting in describeSettings(location, locations.kinds)" :key="setting.title">
          {{ kindTitle(location.kind) === setting.title ? setting.title : t('locations.setting', { kind: kindTitle(location.kind), setting: setting.title }) }}:
          <span class="numeric">{{ setting.value }}</span>
        </span>
        <span v-if="location.available && spaceText(spaces[location.name])" class="numeric" data-testid="location-space">{{ spaceText(spaces[location.name]) }}</span>
        <span v-if="location.problem" class="problem">{{ location.problem }}</span>
        <template #actions>
          <AppButton v-if="location.available" kind="secondary" icon="i-lucide-folder-open" :to="`/locations/${location.name}`" :aria-label="t('files.openOne', { name: location.name })">{{ t('files.open') }}</AppButton>
          <UDropdownMenu :items="menu(location)" :content="{ align: 'end' }">
            <AppButton kind="quiet" icon="i-lucide-ellipsis" :aria-label="t('locations.more', { name: location.name })" />
          </UDropdownMenu>
        </template>
      </ItemRow>
      <template #empty>
        <UEmpty
          icon="i-lucide-folder-plus"
          :title="t('locations.empty.title')"
          :description="t('locations.empty.description')"
          :actions="[{ label: t('locations.new'), icon: 'i-lucide-plus', onClick: () => (adding = true) }]"
          variant="naked"
          size="lg"
          class="py-12"
        />
      </template>
    </ItemList>

    <LocationDialog v-model:open="adding" />
    <LocationDialog v-model:open="editOpen" :location="editing" />
    <ConfirmDialog
      v-model:open="removeOpen"
      :title="t('locations.removeTitle', { name: removing?.name })"
      :description="t('locations.removeDescription')"
      :action="t('locations.remove')"
      danger
      :run="() => locations.remove(removing!.name)"
    />
  </div>
</template>

<style scoped>
.page {
  max-width: var(--content-max-width);
}
.problem {
  color: var(--color-warning);
}
</style>
