<script setup lang="ts">
import { useI18n } from 'vue-i18n'
import { useToast } from '@nuxt/ui/composables'
import { computed, ref, watch } from 'vue'
import { NaqelError } from '../../api/client'
import { same, sourcesOf } from '../../lib/server-settings'
import { useSettings } from '../../stores/settings'

// Where the catalog finds plugins: NuGet feeds or folders of packages on the server, one per line, searched in order
const settings = useSettings()
const toast = useToast()
const { t } = useI18n()

const text = ref<string | null>(null)
const kept = ref<string[]>([])
const saving = ref(false)
const problem = ref<string | null>(null)

watch(
  () => settings.current?.pluginSources,
  (sources) => {
    if (!sources) return
    if (text.value === null || same(sourcesOf(text.value), kept.value)) text.value = sources.join('\n')
    kept.value = [...sources]
  },
  { immediate: true },
)
const changed = computed(() => text.value !== null && !same(sourcesOf(text.value), kept.value))

async function save(): Promise<void> {
  if (text.value === null || !settings.current) return
  saving.value = true
  problem.value = null
  try {
    const sources = sourcesOf(text.value)
    await settings.save({ ...settings.current, pluginSources: sources })
    kept.value = sources
    text.value = sources.join('\n')
    toast.add({ color: 'success', icon: 'i-lucide-circle-check', title: t('plugins.sources.saved') })
  } catch (error) {
    problem.value = error instanceof NaqelError ? error.message : String(error)
  } finally {
    saving.value = false
  }
}
</script>

<template>
  <USkeleton v-if="text === null" class="h-24 w-full" />
  <form v-else class="form" novalidate @submit.prevent="save">
    <UFormField :label="t('plugins.sources.label')" :help="t('plugins.sources.help')">
      <UTextarea
        dir="auto"
        v-model="text"
        :rows="3"
        autoresize
        class="w-full"
        :ui="{ base: 'font-(family-name:--font-numeric) text-xs' }"
        placeholder="https://api.nuget.org/v3/index.json"
      />
    </UFormField>
    <p v-if="problem" class="form__error" role="alert">{{ problem }}</p>
    <div class="form__actions">
      <AppButton kind="quiet" icon="i-lucide-puzzle" to="/plugins" class="me-auto">{{ t('plugins.sources.searchCatalog') }}</AppButton>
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
.form__error {
  color: var(--color-danger);
}
.form__actions {
  display: flex;
  justify-content: flex-end;
  gap: var(--space-2);
}
</style>
