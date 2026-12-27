<script setup lang="ts">
import { useToast } from '@nuxt/ui/composables'
import { computed, ref, watch } from 'vue'
import { useI18n } from 'vue-i18n'
import { translatePluginMessage } from '../../i18n/plugins'
import { messageOf } from '../../lib/errors'
import { bytes } from '../../lib/format'
import { backendText, spaceTaken, spaceText } from '../../lib/locations'
import { defaultLimit, same, withWorkFolder, workFolderFields, type WorkFolderFields, type WorkFolderUse } from '../../lib/server-settings'
import { useDesktop } from '../../stores/desktop'
import { useSettings } from '../../stores/settings'
import ConfirmDialog from '../common/ConfirmDialog.vue'
import FieldGroup from '../common/FieldGroup.vue'
import PageSheet from '../common/PageSheet.vue'
import ShareBar from '../common/ShareBar.vue'

// The folder transfers work in where they need a real one, such as a video's: where it is, what holds it, what's in it and
// how much room there is, or why it can't be used; and another one or another limit for it, tried and saved. A sheet of the page.
const settings = useSettings()
const desktop = useDesktop()
const toast = useToast()
const { t } = useI18n()

const fields = ref<WorkFolderFields | null>(null)
const kept = ref<WorkFolderFields | null>(null)
const problem = ref<string | null>(null)
watch(
  () => settings.current,
  (current) => {
    if (!current) return
    const next = workFolderFields(current)
    // Its place and its room are asked for again only where they changed
    if (!settings.workFolder || !kept.value || !same(next, kept.value)) void settings.loadWorkFolder().catch((failure) => (problem.value = messageOf(failure)))
    // A change from elsewhere shows, unless something's typed that it would undo
    if (!fields.value || !kept.value || same(fields.value, kept.value)) fields.value = { ...next }
    kept.value = next
  },
  { immediate: true },
)

const info = computed(() => settings.workFolder)
const used = computed(() => {
  const { used, limit } = info.value ?? {}
  return limit ? t('settings.workFolder.usedOf', { used: bytes(used ?? 0), limit: bytes(limit) }) : t('settings.workFolder.used', { used: bytes(used ?? 0) })
})
// Why transfers can't work there now, and whether that's what it was on that's gone, so that they can go on without it
const wrong = computed(() => {
  const error = info.value?.problem
  return error ? { text: translatePluginMessage(null, error.key, error.message, error.arguments), backend: error.arguments?.backend } : null
})
const without = ref(false)

const changed = computed(() => fields.value !== null && kept.value !== null && !same(fields.value, kept.value))
const limitError = computed(() => (fields.value?.limit != null && fields.value.limit < 0 ? t('settings.workFolder.wrongLimit') : undefined))
const limitWithout = computed(() => (fields.value && info.value ? defaultLimit(fields.value, info.value) : null))
// When it's used, as Naqel was started where nothing's chosen, which choosing that again goes back to
const uses = computed(() => [{ label: t('settings.workFolder.whenNeeded'), value: 'WhenNeeded' as const }, { label: t('settings.workFolder.whenThereIsRoom'), value: 'WhenThereIsRoom' as const }])
const use = computed({
  get: () => fields.value?.use ?? info.value?.useStartedWith ?? 'WhenNeeded',
  set: (chosen: WorkFolderUse) => fields.value && (fields.value.use = chosen === info.value?.useStartedWith ? null : chosen),
})
const pathHelp = computed(() => t(desktop.available ? 'settings.workFolder.pathHelpDesktop' : 'settings.workFolder.pathHelp', { path: info.value?.startedWith ?? '' }))

async function browse(): Promise<void> {
  const folder = await desktop.pickFolder(t('settings.workFolder.title')).catch(() => null)
  if (folder && fields.value) fields.value.path = folder.path
}

// What's typed is tried, or the one it was started with, where nothing is
const testing = ref(false)
async function test(): Promise<void> {
  if (!fields.value || !info.value) return
  testing.value = true
  try {
    await settings.testWorkFolder(fields.value.path.trim() || info.value.startedWith)
    toast.add({ color: 'success', icon: 'i-lucide-circle-check', title: t('settings.workFolder.works') })
  } catch (failure) {
    toast.add({ color: 'error', icon: 'i-lucide-circle-x', title: t('settings.workFolder.failed'), description: messageOf(failure) })
  } finally {
    testing.value = false
  }
}

const saving = ref(false)
async function save(): Promise<void> {
  if (!fields.value || !kept.value || !settings.current || limitError.value) return
  saving.value = true
  problem.value = null
  try {
    const moved = fields.value.path.trim() !== kept.value.path
    await settings.save(withWorkFolder(settings.current, fields.value))
    fields.value = { ...fields.value, path: fields.value.path.trim() }
    kept.value = { ...fields.value }
    await settings.loadWorkFolder()
    toast.add({ color: 'success', icon: 'i-lucide-circle-check', title: t('settings.workFolder.saved'), description: moved ? t('settings.workFolder.runningStay') : undefined })
  } catch (failure) {
    problem.value = messageOf(failure)
  } finally {
    saving.value = false
  }
}
</script>

<template>
  <PageSheet id="work-folder" :title="t('settings.workFolder.title')" :description="t('settings.workFolder.description')" padded>
    <p v-if="!info && problem" class="error" role="alert">{{ problem }}</p>
    <div v-else-if="!fields || !info" aria-busy="true" :aria-label="t('settings.workFolder.loading')"><USkeleton class="h-14 w-full" /></div>
    <form v-else class="form" novalidate @submit.prevent="save">
      <div class="now" data-testid="work-folder-now">
        <div class="now__place">
          <span class="now__path"><bdi>{{ info.path }}</bdi></span>
          <span v-if="backendText(info)">{{ t('locations.backend') }}: <bdi>{{ backendText(info) }}</bdi></span>
          <span v-if="!wrong">{{ used }}</span>
        </div>
        <div v-if="spaceText(info)" class="now__room">
          <span>{{ spaceText(info) }}</span>
          <ShareBar :share="spaceTaken(info)" />
        </div>
      </div>
      <UAlert
        v-if="wrong"
        color="warning"
        variant="soft"
        icon="i-lucide-triangle-alert"
        :title="wrong.text"
        :actions="wrong.backend ? [{ label: t('locations.missing.use'), color: 'neutral', variant: 'outline', onClick: () => void (without = true) }] : []"
      />
      <FieldGroup layout="rows">
        <UFormField class="field" :label="t('settings.workFolder.path')" :description="pathHelp">
          <div class="path">
            <UInput v-model="fields.path" dir="ltr" autocomplete="off" spellcheck="false" :placeholder="info.startedWith" class="flex-1" />
            <AppButton v-if="desktop.available" kind="secondary" icon="i-lucide-folder-search" @click="browse">{{ t('locations.adding.chooseFolder') }}</AppButton>
          </div>
        </UFormField>
        <UFormField class="field" :label="t('settings.workFolder.limit')" :description="t('settings.workFolder.limitHelp')" :error="limitError">
          <UInputNumber v-model="fields.limit" :step-snapping="false" :placeholder="limitWithout === null ? t('settings.workFolder.unlimited') : String(limitWithout)" class="w-full sm:max-w-60" />
        </UFormField>
        <UFormField class="field" :label="t('settings.workFolder.use')" :description="t('settings.workFolder.useHelp')">
          <USelect v-model="use" :items="uses" class="w-full sm:max-w-60" />
        </UFormField>
      </FieldGroup>
      <p v-if="problem" class="error" role="alert">{{ problem }}</p>
      <div class="form__actions">
        <AppButton kind="secondary" class="me-auto" icon="i-lucide-plug-zap" :loading="testing" @click="test">{{ t('locations.test') }}</AppButton>
        <AppButton v-if="changed" kind="quiet" @click="fields = { ...kept! }">{{ t('settings.transfers.undo') }}</AppButton>
        <AppButton type="submit" :loading="saving" :disabled="!changed">{{ t('settings.transfers.save') }}</AppButton>
      </div>
    </form>
    <ConfirmDialog
      v-model:open="without"
      :title="t('locations.missing.useTitle', { name: info?.path, backend: wrong?.backend })"
      :description="t('settings.workFolder.useDescription')"
      :action="t('locations.missing.useAction')"
      :run="() => settings.useWorkFolderWithoutMount(info!.path)"
    />
  </PageSheet>
</template>

<style scoped>
.form {
  display: flex;
  flex-direction: column;
  gap: var(--space-4);
}
.now {
  display: flex;
  flex-wrap: wrap;
  gap: var(--space-2) var(--space-6);
  color: var(--color-text-muted);
  font-size: var(--text-sm);
}
.now__place {
  display: flex;
  flex: 1 1 var(--rule-width);
  flex-direction: column;
  min-width: 0;
  overflow-wrap: anywhere;
}
.now__path {
  color: var(--color-text);
  font-size: var(--text-md);
  font-weight: var(--weight-medium);
}
.now__room {
  display: flex;
  flex: 0 1 var(--rule-width);
  flex-direction: column;
  gap: var(--space-1);
}
.path {
  display: flex;
  gap: var(--space-2);
}
.error {
  color: var(--color-danger);
}
.form__actions {
  display: flex;
  justify-content: flex-end;
  gap: var(--space-2);
}
</style>
