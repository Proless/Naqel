<script setup lang="ts">
import type { DropdownMenuItem } from '@nuxt/ui'
import { useToast } from '@nuxt/ui/composables'
import { computed, onMounted, ref } from 'vue'
import { NaqelError } from '../api/client'
import ConfirmDialog from '../components/common/ConfirmDialog.vue'
import ItemList from '../components/common/ItemList.vue'
import ItemRow from '../components/common/ItemRow.vue'
import PageHeader from '../components/layout/PageHeader.vue'
import AddLocationDialog from '../components/locations/AddLocationDialog.vue'
import { copyText } from '../lib/clipboard'
import { describeSettings, writeModes, type LocationInfo } from '../lib/locations'
import { useLocations } from '../stores/locations'
import { useServer } from '../stores/server'
import { useSettings } from '../stores/settings'

// The server's storage locations: the places transfers read from and save to, set up once by name, as the desktop's Locations
const locations = useLocations()
const server = useServer()
const settings = useSettings()
const toast = useToast()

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

const subtitle = computed(() =>
  locations.loaded && locations.all.length > 0 ? `${locations.all.length} ${locations.all.length === 1 ? 'location' : 'locations'}` : undefined,
)
const kindTitle = (kind: string) => locations.kinds.find((each) => each.kind === kind)?.title ?? kind
const modeText = (location: LocationInfo) => writeModes.find((mode) => mode.value === location.mode)?.label ?? location.mode

const adding = ref(false)
const removing = ref<LocationInfo | null>(null)
const removeOpen = ref(false)

// Where downloads go when they're added without saying, as Settings has it
async function makeDefault(location: LocationInfo): Promise<void> {
  if (!settings.current) return
  try {
    await settings.save({ ...settings.current, defaultDestination: location.uri })
    toast.add({ color: 'success', icon: 'i-lucide-circle-check', title: `Downloads go to ${location.name} by default` })
  } catch (failure) {
    toast.add({ color: 'error', icon: 'i-lucide-circle-x', title: "Couldn't make it the default", description: failure instanceof NaqelError ? failure.message : String(failure) })
  }
}

function menu(location: LocationInfo): DropdownMenuItem[] {
  return [
    ...(location.uri === server.defaultDestination || !location.available
      ? []
      : [{ label: 'Make default', icon: 'i-lucide-star', onSelect: () => void makeDefault(location) }]),
    {
      label: 'Copy link',
      icon: 'i-lucide-copy',
      onSelect: async () => {
        await copyText(location.uri)
        toast.add({ color: 'success', icon: 'i-lucide-copy', title: 'Link copied' })
      },
    },
    {
      label: 'Remove',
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
    <PageHeader title="Locations" :subtitle="subtitle">
      <UButton icon="i-lucide-plus" size="lg" :disabled="!locations.loaded" @click="adding = true">New location</UButton>
    </PageHeader>

    <ItemList label="Locations" :loaded="locations.loaded" :count="locations.all.length" :error="error" data-testid="locations" @retry="load">
      <ItemRow
        v-for="location in locations.all"
        :key="location.name"
        :icon="location.kind === 'folder' ? 'i-lucide-folder' : 'i-lucide-hard-drive'"
        :title="location.name"
        :muted="!location.available"
        :data-location="location.name"
      >
        <template #badges>
          <UBadge v-if="location.uri === server.defaultDestination" color="primary" variant="soft" class="rounded-full">Default</UBadge>
          <UBadge v-if="!location.available" color="warning" variant="soft" icon="i-lucide-triangle-alert" class="rounded-full">Unavailable</UBadge>
        </template>
        <span class="numeric">{{ location.uri }}</span>
        <span v-for="setting in describeSettings(location, locations.kinds)" :key="setting.title">
          {{ kindTitle(location.kind) === setting.title ? setting.title : `${kindTitle(location.kind)} · ${setting.title}` }}:
          <span class="numeric">{{ setting.value }}</span>
        </span>
        <span>When a file is already there: {{ modeText(location).toLowerCase() }}</span>
        <span v-if="location.problem" class="problem">{{ location.problem }}</span>
        <template #actions>
          <UDropdownMenu :items="menu(location)" :content="{ align: 'end' }">
            <UButton icon="i-lucide-ellipsis" color="neutral" variant="ghost" :aria-label="`More for ${location.name}`" />
          </UDropdownMenu>
        </template>
      </ItemRow>
      <template #empty>
        <UEmpty
          icon="i-lucide-folder-plus"
          title="No locations yet"
          description="Transfers read from and save to a location: a folder on the server, set up once by name."
          :actions="[{ label: 'New location', icon: 'i-lucide-plus', onClick: () => (adding = true) }]"
          variant="naked"
          size="lg"
          class="py-12"
        />
      </template>
    </ItemList>

    <AddLocationDialog v-model:open="adding" />
    <ConfirmDialog
      v-model:open="removeOpen"
      :title="`Remove ${removing?.name}?`"
      description="Transfers that use it fail when they next need it. What's in it stays."
      action="Remove"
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
