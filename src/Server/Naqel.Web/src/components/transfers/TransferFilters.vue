<script setup lang="ts">
import { computed, nextTick, ref } from 'vue'
import { useI18n } from 'vue-i18n'
import { transferSorts, type TransferSort } from '../../lib/actions'
import { labelsOf, transferTypes, typeLooks, type TransferFilter, type TransferType } from '../../lib/transfers'
import { useLocations } from '../../stores/locations'
import { useTransfers } from '../../stores/transfers'

// Which transfers the page shows, and in which order, in the page's header: by name, type, location and, once a
// transfer has any, label; where there's little
// room each behind a button, the name's field below the title
const props = defineProps<{ narrow: boolean }>()
const filter = defineModel<TransferFilter>('filter', { required: true })
const search = defineModel<string>('search', { required: true })
const sort = defineModel<TransferSort>('sort', { required: true })
const locations = useLocations()
const store = useTransfers()
const { t } = useI18n()

const types = computed(() => [{ label: t('transfers.filter.allTypes'), value: 'any' }, ...transferTypes.map((type) => ({ label: typeLooks[type].label, value: type, icon: typeLooks[type].icon }))])
const places = computed(() => [{ label: t('transfers.filter.everyLocation'), value: 'any' }, ...locations.all.map(({ name, title }) => ({ label: title, value: name }))])
// Progress changes the transfers many times a second, but seldom their labels; the one chosen stays, also once none has it
const labels = computed<string[]>((before) => {
  const now = labelsOf(store.all)
  if (filter.value.label !== null && !now.includes(filter.value.label)) now.push(filter.value.label)
  return before && before.join('\n') === now.join('\n') ? before : now
})
// A label may be any word, so it's told from the choice of all by what's before it
const tags = computed(() => [{ label: t('transfers.filter.allLabels'), value: 'any' }, ...labels.value.map((label) => ({ label, value: `label:${label}` }))])
const chosen = computed(() => [
  { name: 'type', label: t('transfers.filter.type'), items: types.value, value: filter.value.type ?? 'any', set: (value: string) => (filter.value = { ...filter.value, type: value === 'any' ? null : (value as TransferType) }) },
  { name: 'location', label: t('transfers.filter.location'), items: places.value, value: filter.value.location ?? 'any', set: (value: string) => (filter.value = { ...filter.value, location: value === 'any' ? null : value }) },
  ...(labels.value.length > 0
    ? [{ name: 'label', label: t('transfers.filter.label'), items: tags.value, value: filter.value.label === null ? 'any' : `label:${filter.value.label}`, set: (value: string) => (filter.value = { ...filter.value, label: value === 'any' ? null : value.slice('label:'.length) }) }]
    : []),
  { name: 'sort', label: t('transfers.filter.sort'), items: transferSorts, value: sort.value, set: (value: string) => (sort.value = value as TransferSort) },
])
const narrowed = computed(() => filter.value.type !== null || filter.value.location !== null || filter.value.label !== null)

const searching = ref(search.value !== '')
const field = ref<{ inputRef: HTMLInputElement | null } | null>(null)
async function toggleSearch(): Promise<void> {
  searching.value = !searching.value
  if (!searching.value) search.value = ''
  await nextTick()
  field.value?.inputRef?.focus()
}
</script>

<template>
  <template v-if="props.narrow">
    <AppButton kind="quiet" square icon="i-lucide-search" :aria-label="t('transfers.filter.name')" :aria-expanded="searching" @click="toggleSearch" />
    <UPopover :content="{ align: 'end' }">
      <AppButton :kind="narrowed ? 'secondary' : 'quiet'" square icon="i-lucide-sliders-horizontal" :aria-label="t('transfers.filter.filters')" data-testid="filters" />
      <template #content>
        <div class="filters__sheet">
          <UFormField v-for="each in chosen" :key="each.name" :label="each.label">
            <USelect :model-value="each.value" :items="each.items" class="w-full" :data-testid="each.name" @update:model-value="(value) => each.set(String(value))" />
          </UFormField>
        </div>
      </template>
    </UPopover>
    <UInput v-if="searching" ref="field" v-model="search" dir="auto" icon="i-lucide-search" :placeholder="t('transfers.filter.name')" :aria-label="t('transfers.filter.name')" class="basis-full" @keydown.esc="toggleSearch" />
  </template>
  <template v-else>
    <UInput v-model="search" dir="auto" icon="i-lucide-search" :placeholder="t('transfers.filter.name')" :aria-label="t('transfers.filter.name')" class="name" />
    <USelect
      v-for="each in chosen"
      :key="each.name"
      :model-value="each.value"
      :items="each.items"
      :aria-label="each.label"
      :data-testid="each.name"
      :ui="{ content: 'min-w-fit' }"
      class="max-w-52"
      @update:model-value="(value) => each.set(String(value))"
    />
  </template>
</template>

<style scoped>
/* The name's field is narrower where that keeps them all on one line */
.name {
  flex: 1 1 var(--filter-min-width);
  width: var(--filter-width);
  max-width: var(--filter-width);
}
.filters__sheet {
  display: flex;
  flex-direction: column;
  gap: var(--space-3);
  width: var(--sidebar-width);
  padding: var(--space-4);
}
</style>
