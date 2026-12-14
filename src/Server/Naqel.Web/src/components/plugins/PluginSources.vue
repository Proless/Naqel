<script setup lang="ts">
import { useI18n } from 'vue-i18n'
import { useToast } from '@nuxt/ui/composables'
import { computed, onMounted, ref, watch } from 'vue'
import { NaqelError } from '../../api/client'
import { same, sourceErrors, sourceNameFor, sourceRows, sourcesFrom, type SourceRow } from '../../lib/server-settings'
import { usePlugins } from '../../stores/plugins'
import { useSettings } from '../../stores/settings'

// Where the catalog finds plugins, searched in order: the plugins that come with Naqel first, which can't be changed,
// then NuGet feeds or folders of packages on the server, each named, turned on or off, moved up or down and removed.
// Says when they're saved.
const emit = defineEmits<{ saved: [] }>()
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
    emit('saved')
  } catch (error) {
    problem.value = error instanceof NaqelError ? error.message : String(error)
  } finally {
    saving.value = false
  }
}
</script>

<template>
  <USkeleton v-if="rows === null" class="h-24 w-full" />
  <form v-else class="form" novalidate @submit.prevent="save">
    <ol class="sources" :aria-label="t('plugins.sources.title')" data-testid="sources">
      <li v-if="bundled" class="source source--bundled" data-testid="bundled-source">
        <UIcon name="i-lucide-lock" class="source__lock" />
        <div class="source__fixed">
          <span class="source__name">{{ t('plugins.sources.bundled') }}</span>
          <bdi class="source__address numeric">{{ bundled.address }}</bdi>
        </div>
        <span class="source__note">{{ t('plugins.sources.alwaysFirst') }}</span>
      </li>
      <li v-for="(row, index) in rows" :key="index" class="source" :data-source="row.address">
        <USwitch v-model="row.enabled" :aria-label="t('plugins.sources.use', { name: row.name || row.address })" class="source__switch" />
        <div class="source__fields">
          <UFormField :label="t('plugins.sources.name')" :error="showErrors ? errors[index]?.name : undefined" class="source__name-field">
            <UInput v-model="row.name" dir="auto" class="w-full" :placeholder="sourceNameFor(row.address)" />
          </UFormField>
          <UFormField :label="t('plugins.sources.address')" :error="showErrors ? errors[index]?.address : undefined" class="source__address-field">
            <UInput
              v-model="row.address"
              :placeholder="feedExample"
              dir="ltr"
              class="w-full"
              :ui="{ base: 'font-(family-name:--font-numeric) text-xs' }"
              @blur="nameIfEmpty(row)"
            />
          </UFormField>
        </div>
        <div class="source__actions">
          <AppButton kind="quiet" icon="i-lucide-arrow-up" :disabled="index === 0" :aria-label="t('plugins.sources.up', { name: row.name || row.address })" @click="move(index, -1)" />
          <AppButton kind="quiet" icon="i-lucide-arrow-down" :disabled="index === rows.length - 1" :aria-label="t('plugins.sources.down', { name: row.name || row.address })" @click="move(index, 1)" />
          <AppButton kind="danger-quiet" icon="i-lucide-trash-2" :aria-label="t('plugins.sources.remove', { name: row.name || row.address })" @click="remove(index)" />
        </div>
      </li>
    </ol>
    <p class="form__help">{{ t('plugins.sources.help') }}</p>
    <p v-if="problem" class="form__error" role="alert">{{ problem }}</p>
    <div class="form__actions">
      <AppButton kind="secondary" icon="i-lucide-plus" class="me-auto" data-testid="add-source" @click="add">{{ t('plugins.sources.add') }}</AppButton>
      <AppButton type="submit" :loading="saving" :disabled="!changed">{{ t('plugins.sources.save') }}</AppButton>
    </div>
  </form>
</template>

<style scoped>
.form {
  display: flex;
  flex-direction: column;
  gap: var(--space-4);
}
.sources {
  display: flex;
  flex-direction: column;
  margin: 0;
  padding: 0;
  list-style: none;
  border: var(--line-thin) solid var(--color-border);
  border-radius: var(--radius-md);
}
.source {
  display: flex;
  align-items: flex-start;
  gap: var(--space-3);
  padding: var(--space-3) var(--space-4);
}
.source + .source {
  border-top: var(--line-thin) solid var(--color-border);
}
.source--bundled {
  align-items: center;
  background: var(--color-surface-muted);
}
.source__lock {
  flex: none;
  color: var(--color-text-muted);
}
.source__switch {
  flex: none;
  margin-top: var(--space-6);
}
.source__fixed {
  display: flex;
  flex: 1;
  flex-direction: column;
  min-width: 0;
}
.source__name {
  font-weight: var(--weight-medium);
}
.source__address {
  overflow: hidden;
  color: var(--color-text-muted);
  font-size: var(--text-xs);
  text-overflow: ellipsis;
  white-space: nowrap;
}
.source__note {
  flex: none;
  color: var(--color-text-muted);
  font-size: var(--text-xs);
}
.source__fields {
  display: grid;
  flex: 1;
  grid-template-columns: minmax(0, 1fr) minmax(0, 2fr);
  gap: var(--space-3);
  min-width: 0;
}
.source__actions {
  display: flex;
  flex: none;
  gap: var(--space-1);
  margin-top: var(--space-6);
}
.form__help {
  color: var(--color-text-muted);
  font-size: var(--text-sm);
}
.form__error {
  color: var(--color-danger);
}
.form__actions {
  display: flex;
  justify-content: flex-end;
  gap: var(--space-2);
}
@media (max-width: 639px) {
  .source__fields {
    grid-template-columns: minmax(0, 1fr);
  }
}
</style>
