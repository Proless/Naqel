<script setup lang="ts">
import { useI18n } from 'vue-i18n'
import type { DropdownMenuItem } from '@nuxt/ui'
import { useToast } from '@nuxt/ui/composables'
import { computed, onMounted, ref } from 'vue'
import { useRouter } from 'vue-router'
import ConfirmDialog from '../components/common/ConfirmDialog.vue'
import ItemList from '../components/common/ItemList.vue'
import ItemRow from '../components/common/ItemRow.vue'
import PageHeader from '../components/layout/PageHeader.vue'
import LocationDialog from '../components/locations/LocationDialog.vue'
import ShareBar from '../components/common/ShareBar.vue'
import { copyText } from '../lib/clipboard'
import { placeOf } from '../lib/destinations'
import { useLocationTest } from '../composables/useLocationTest'
import { backendText, describeSettings, iconOf, missingText, spaceTaken, spaceText, type LocationInfo } from '../lib/locations'
import { messageOf } from '../lib/errors'
import { useLocations } from '../stores/locations'
import { useServer } from '../stores/server'
import { useSettings } from '../stores/settings'

// The locations: the places transfers read from and save to, set up once by name, each with how much room it has, and
// leading to its files
const locations = useLocations()
const server = useServer()
const settings = useSettings()
const router = useRouter()
const toast = useToast()
const { t } = useI18n()
const tests = useLocationTest()

const error = ref<string | null>(null)
async function load(): Promise<void> {
  error.value = null
  try {
    await locations.load()
  } catch (failure) {
    error.value = messageOf(failure)
  }
}
onMounted(load)

const subtitle = computed(() =>
  locations.loaded && locations.all.length > 0 ? t('locations.count', { count: locations.all.length }) : undefined,
)
const kindTitle = (kind: string) => locations.titleOf(kind)

const adding = ref(false)
const editing = ref<LocationInfo | null>(null)
const editOpen = ref(false)
const removing = ref<LocationInfo | null>(null)
const removeOpen = ref(false)
const without = ref<LocationInfo | null>(null)
const withoutOpen = ref(false)
const missingOf = (location: LocationInfo) => (location.available ? missingText(locations.details[location.name]) : null)

// Where downloads go when they're added without saying, as Settings has it, maybe in a folder of it
const isDefault = (location: LocationInfo) => placeOf(server.defaultDestination)?.name === location.name
async function makeDefault(location: LocationInfo): Promise<void> {
  if (!settings.current) return
  try {
    await settings.save({ ...settings.current, defaultDestination: location.uri })
    toast.add({ color: 'success', icon: 'i-lucide-circle-check', title: t('locations.madeDefault', { name: location.title }) })
  } catch (failure) {
    toast.add({ color: 'error', icon: 'i-lucide-circle-x', title: t('locations.defaultFailed'), description: messageOf(failure) })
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
    ...(missingOf(location)
      ? [
          {
            label: t('locations.missing.use'),
            icon: 'i-lucide-unplug',
            onSelect: () => {
              without.value = location
              withoutOpen.value = true
            },
          },
        ]
      : []),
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
      <AppButton icon="i-lucide-plus" :disabled="!locations.loaded" @click="adding = true">{{ t('locations.new') }}</AppButton>
    </PageHeader>

    <ItemList :label="t('nav.locations')" :loaded="locations.loaded" :count="locations.all.length" :error="error" data-testid="locations" @retry="load">
      <ItemRow
        v-for="location in locations.all"
        :key="location.name"
        :icon="iconOf(location)"
        :title="location.title"
        :muted="!location.available"
        :to="location.available ? router.resolve({ name: 'location-files', params: { name: location.name } }).path : null"
        :to-label="t('files.openOne', { name: location.title })"
        :data-location="location.name"
      >
        <template #badges>
          <UBadge v-if="isDefault(location)" color="primary" variant="soft" class="rounded-full">{{ t('locations.default') }}</UBadge>
          <UBadge v-if="!location.available" color="warning" variant="soft" icon="i-lucide-triangle-alert" class="rounded-full">{{ t('locations.unavailable') }}</UBadge>
          <UBadge v-else-if="missingOf(location)" color="warning" variant="soft" icon="i-lucide-unplug" class="rounded-full" data-testid="location-missing">{{ missingOf(location)!.badge }}</UBadge>
        </template>
        <!-- The same for every kind, once its storage has said it; until then, or where it doesn't, its settings -->
        <template v-if="locations.details[location.name]?.path">
          <span data-testid="location-path">{{ t('locations.path') }}: <bdi>{{ locations.details[location.name]!.path }}</bdi></span>
          <span v-if="backendText(locations.details[location.name])" data-testid="location-backend">
            {{ t('locations.backend') }}: <bdi>{{ backendText(locations.details[location.name]) }}</bdi>
          </span>
        </template>
        <template v-else>
          <span v-for="setting in describeSettings(location, locations.kinds)" :key="setting.title">
            {{ kindTitle(location.kind) === setting.title ? setting.title : t('locations.setting', { kind: kindTitle(location.kind), setting: setting.title }) }}:
            <bdi>{{ setting.value }}</bdi>
          </span>
        </template>
        <span v-if="location.problem" class="problem">{{ location.problem }}</span>
        <span v-else-if="missingOf(location)" class="problem">{{ missingOf(location)!.why }}</span>
        <template v-if="location.available && spaceText(locations.details[location.name])" #aside>
          <div class="room">
            <span data-testid="location-space">{{ spaceText(locations.details[location.name]) }}</span>
            <ShareBar :share="spaceTaken(locations.details[location.name])" />
          </div>
        </template>
        <template #actions>
          <UDropdownMenu :items="menu(location)" :content="{ align: 'end' }">
            <AppButton kind="quiet" icon="i-lucide-ellipsis" :aria-label="t('locations.more', { name: location.title })" />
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
          class="py-12"
        />
      </template>
    </ItemList>

    <LocationDialog v-model:open="adding" />
    <LocationDialog v-model:open="editOpen" :location="editing" />
    <ConfirmDialog
      v-model:open="withoutOpen"
      :title="t('locations.missing.useTitle', { name: without?.title, backend: without ? locations.details[without.name]?.missing : '' })"
      :description="t('locations.missing.useDescription')"
      :action="t('locations.missing.useAction')"
      :run="() => locations.useWithoutMount(without!.name)"
    />
    <ConfirmDialog
      v-model:open="removeOpen"
      :title="t('locations.removeTitle', { name: removing?.title })"
      :description="t('locations.removeDescription')"
      :action="t('locations.remove')"
      danger
      :run="() => locations.remove(removing!.name)"
    />
  </div>
</template>

<style scoped>
.problem {
  color: var(--color-warning);
}
.room {
  display: flex;
  flex-direction: column;
  gap: var(--space-1-5);
  min-width: var(--space-min-width);
}
</style>
