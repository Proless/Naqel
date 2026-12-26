<script setup lang="ts">
import { useI18n } from 'vue-i18n'
import { useToast } from '@nuxt/ui/composables'
import { computed, onMounted, ref, watch } from 'vue'
import PageSheet from '../common/PageSheet.vue'
import { same, sourceErrors, sourceNameFor, sourceRows, sourcesFrom, type SourceRow } from '../../lib/server-settings'
import { messageOf } from '../../lib/errors'
import { usePlugins } from '../../stores/plugins'
import { useSettings } from '../../stores/settings'

// Where the catalog finds plugins, searched in order: the plugins that come with Naqel first, which can't be changed,
// then NuGet feeds or folders of packages on the server, each named, turned on or off, moved up or down and removed.
// Says when they're saved. A page of Settings.
// What a feed's address looks like
const feedExample = 'https://api.nuget.org/v3/index.json'
const settings = useSettings()
const plugins = usePlugins()
const toast = useToast()
const { t } = useI18n()

const rows = ref<SourceRow[] | null>(null)
const kept = ref<SourceRow[]>([])
const saving = ref(false)
const problem = ref<string | null>(null)
const showErrors = ref(false)
const bundled = computed(() => plugins.sources.find((source) => source.builtIn) ?? null)

onMounted(() => void plugins.loadSources().catch(() => undefined))
watch(
  () => settings.current?.pluginSources,
  (sources) => {
    if (!sources) return
    const now = sourceRows(sources)
    if (rows.value === null || same(rows.value, kept.value)) rows.value = now.map((row) => ({ ...row }))
    kept.value = now
  },
  { immediate: true },
)
const changed = computed(() => rows.value !== null && !same(sourcesFrom(rows.value), sourcesFrom(kept.value)))
const errors = computed(() => sourceErrors(rows.value ?? []))
const valid = computed(() => errors.value.every((each) => !each.name && !each.address))

function add(): void {
  rows.value?.push({ name: '', address: '', enabled: true })
}
function move(index: number, by: -1 | 1): void {
  const list = rows.value!
  const [row] = list.splice(index, 1)
  list.splice(index + by, 0, row!)
}
function remove(index: number): void {
  rows.value!.splice(index, 1)
}
// A source typed without a name is named after its address
function nameIfEmpty(row: SourceRow): void {
  if (!row.name.trim()) row.name = sourceNameFor(row.address)
}

async function save(): Promise<void> {
  if (rows.value === null || !settings.current) return
  rows.value.forEach(nameIfEmpty)
  showErrors.value = true
  if (!valid.value) return
  saving.value = true
  problem.value = null
  try {
    const sources = sourcesFrom(rows.value)
    await settings.save({ ...settings.current, pluginSources: sources })
    kept.value = sourceRows(sources)
    rows.value = kept.value.map((row) => ({ ...row }))
    toast.add({ color: 'success', icon: 'i-lucide-circle-check', title: t('plugins.sources.saved') })
    void plugins.loadSources().catch(() => undefined)
  } catch (error) {
    problem.value = messageOf(error)
  } finally {
    saving.value = false
  }
}
</script>

<template>
  <form novalidate @submit.prevent="save">
    <PageSheet id="pluginSources" :label="t('plugins.sources.title')">
      <div v-if="rows === null" class="state"><USkeleton class="h-24 w-full" /></div>
      <ol v-else data-testid="sources" :aria-label="t('plugins.sources.title')">
        <li v-if="bundled" class="source source--bundled" data-testid="bundled-source">
          <UIcon name="i-lucide-lock" class="source__lock" aria-hidden="true" />
          <div class="source__fixed">
            <span class="source__name">{{ t('plugins.sources.bundled') }}</span>
            <span class="source__address"><bdi>{{ bundled.address }}</bdi></span>
          </div>
        </li>
        <li v-for="(row, index) in rows" :key="index" class="source" :data-source="row.address">
          <USwitch v-model="row.enabled" :aria-label="t('plugins.sources.use', { name: row.name || row.address })" class="source__switch" />
          <div class="source__fields">
            <UFormField :label="t('plugins.sources.name')" :error="showErrors ? errors[index]?.name : undefined">
              <UInput v-model="row.name" dir="auto" class="w-full" :placeholder="sourceNameFor(row.address)" />
            </UFormField>
            <UFormField :label="t('plugins.sources.address')" :error="showErrors ? errors[index]?.address : undefined">
              <UInput v-model="row.address" :placeholder="feedExample" dir="ltr" class="w-full" @blur="nameIfEmpty(row)" />
            </UFormField>
          </div>
          <div class="source__actions">
            <AppButton kind="quiet" icon="i-lucide-arrow-up" :disabled="index === 0" :aria-label="t('plugins.sources.up', { name: row.name || row.address })" @click="move(index, -1)" />
            <AppButton kind="quiet" icon="i-lucide-arrow-down" :disabled="index === rows.length - 1" :aria-label="t('plugins.sources.down', { name: row.name || row.address })" @click="move(index, 1)" />
            <AppButton kind="quiet" icon="i-lucide-trash-2" :aria-label="t('plugins.sources.remove', { name: row.name || row.address })" @click="remove(index)" />
          </div>
        </li>
      </ol>
      <div v-if="rows !== null" class="foot">
        <p v-if="problem" class="foot__error" role="alert">{{ problem }}</p>
        <AppButton kind="secondary" icon="i-lucide-plus" class="me-auto" data-testid="add-source" @click="add">{{ t('plugins.sources.add') }}</AppButton>
        <AppButton type="submit" :loading="saving" :disabled="!changed">{{ t('plugins.sources.save') }}</AppButton>
      </div>
    </PageSheet>
  </form>
</template>

<style scoped>
.state {
  padding: var(--space-4);
}
.source {
  display: grid;
  grid-template-columns: auto minmax(0, 1fr) auto;
  align-items: start;
  gap: var(--space-3) var(--space-4);
  margin-inline: var(--space-4);
  padding-block: var(--space-4);
}
.source + .source {
  border-top: var(--line-thin) solid var(--color-divider);
}
.source--bundled {
  align-items: center;
  padding-block: var(--space-3);
}
.source__lock {
  color: var(--color-text-muted);
  font-size: var(--icon-lg);
}
/* Beside the fields, below their labels */
.source__switch,
.source__actions {
  margin-top: var(--space-6);
}
.source__switch {
  padding-top: var(--space-2);
}
.source__fixed {
  display: flex;
  flex-direction: column;
  min-width: 0;
}
.source__name {
  font-weight: var(--weight-medium);
}
.source__address {
  color: var(--color-text-muted);
  font-size: var(--text-sm);
  overflow-wrap: anywhere;
}
.source__fields {
  display: grid;
  grid-template-columns: minmax(0, 1fr) minmax(0, 2fr);
  gap: var(--space-3);
}
.source__actions {
  display: flex;
}
.foot {
  display: flex;
  flex-wrap: wrap;
  align-items: center;
  justify-content: flex-end;
  gap: var(--space-2);
  padding: var(--space-3) var(--space-4);
  border-top: var(--line-thin) solid var(--color-divider);
}
.foot__error {
  flex-basis: 100%;
  color: var(--color-danger);
}
/* The fields across the sheet, and the switch and the buttons on a line below them */
@container sheet (max-width: 639px) {
  .source:not(.source--bundled) {
    grid-template-columns: minmax(0, 1fr) auto;
    align-items: center;
  }
  .source__fields {
    grid-column: 1 / -1;
    grid-row: 1;
    grid-template-columns: minmax(0, 1fr);
  }
  .source__switch,
  .source__actions {
    margin-top: 0;
    padding-top: 0;
  }
}
</style>
