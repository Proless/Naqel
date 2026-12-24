<script setup lang="ts">
import { direction, ways, writeModes } from '../../lib/jobs'
import { useToast } from '@nuxt/ui/composables'
import { computed, ref, watch } from 'vue'
import { useI18n } from 'vue-i18n'
import { useLanguage } from '../../composables/useLanguage'
import { NaqelError, type JobInfo } from '../../api/client'
import { canPause, canResume } from '../../lib/actions'
import { copyText } from '../../lib/clipboard'
import { absoluteTime, bytes, isDone, isRunning, jobName, percent, rate, remaining, stateTone, statusText, waitsUntil } from '../../lib/format'
import { useTransfers } from '../../stores/transfers'
import ProgressLine from '../common/ProgressLine.vue'
import StatusMarker from '../common/StatusMarker.vue'
import { useEngines } from '../../stores/engines'
import { useResolvers } from '../../stores/resolvers'
import { usePlugins } from '../../stores/plugins'
import { factTitle, factValue } from '../../lib/facts'
import { translatePlugin, translatePluginMessage, translateSetting } from '../../i18n/plugins'
import { chosenOf } from '../../lib/settings'
import { tabsOf } from '../../lib/views'
import { useJobView } from '../../composables/useJobView'
import { useOpenDialog } from '../../composables/useOpenDialogs'
import { useSignIn } from '../../composables/useSignIn'
import PluginBlocks from '../views/PluginBlocks.vue'

// A transfer in full: its link, where it goes, when, why it failed, its limits and labels, and its files with their
// parts; and what its engine shows of it as it is now, for one that has views, such as a torrent's peers and trackers,
// a tab for each of its groups beside the overview, asked for again while it's open
const open = defineModel<boolean>('open', { default: false })
useOpenDialog(() => open.value)
const props = defineProps<{ job: JobInfo | null }>()
const emit = defineEmits<{ remove: []; show: [jobId: string]; signIn: [] }>()
const transfers = useTransfers()
const engines = useEngines()
const resolvers = useResolvers()
const plugins = usePlugins()
const toast = useToast()
const { t } = useI18n()
const { dir } = useLanguage()
const { serviceFor } = useSignIn()

const speed = ref<number | null>(null)
const connections = ref<number | null>(null)
const labels = ref<string[]>([])
const saving = ref<'limits' | 'labels' | null>(null)

// The fields start from the job as it is when it's opened, and don't jump while being edited: only opening the panel
// or another job resets them, not the job's progress (the sources are compared one by one, not as a new array)
watch(
  [open, () => props.job?.id],
  () => {
    if (!props.job) return
    speed.value = props.job.limits.maxBytesPerSecond > 0 ? Math.round(props.job.limits.maxBytesPerSecond / 1000) : null
    connections.value = props.job.limits.maxConnections
    labels.value = [...props.job.labels]
  },
  { immediate: true },
)

const name = computed(() => (props.job ? jobName(props.job) : ''))
const waiting = computed(() => (props.job ? waitsUntil(props.job) : null))
const pluginId = computed(() => (props.job ? engines.pluginOf(props.job.engine) : null))

// The engine's view of it, its groups as tabs, a tab that goes, as the view changes, back to the overview
const hasViews = computed(() => engines.all.find((each) => each.name === props.job?.engine)?.capabilities.jobViews === true)
const { view: liveView, error: viewError } = useJobView(
  computed(() => props.job?.id ?? null),
  computed(() => open.value && hasViews.value),
)
const tabs = computed(() => tabsOf(liveView.value))
const tab = ref('overview')
const tabItems = computed(() => [
  { label: t('transfers.details.overview'), value: 'overview' },
  ...tabs.value.groups.map((group) => ({ label: translatePlugin(pluginId.value, `groups.${group.key}.title`, group.title), value: `group:${group.key}` })),
])
const shownGroup = computed(() => tabs.value.groups.find((group) => `group:${group.key}` === tab.value) ?? null)
watch([open, () => props.job?.id], () => (tab.value = 'overview'))
watch(shownGroup, (group) => {
  if (!group && tab.value !== 'overview') tab.value = 'overview'
})
// Its own settings, in its engine's plugin's words, as its engine defines them (one it no longer does, as kept), but for
// the files chosen, which are those listed below
const chosenSettings = computed(() => {
  const job = props.job
  if (!job) return []
  const definitions = resolvers.jobSettingsOf(job.resolver)
  return Object.entries(job.settings).filter(([key]) => key !== 'files').map(([key, value]) => {
    const definition = definitions.find((each) => each.key === key)
    if (!definition) return { key, title: key, value }
    const translated = translateSetting(definition, resolvers.wordsOf(job.resolver), 'jobSettings')
    const shown = definition.kind === 'Boolean' ? t(value === 'true' ? 'transfers.adding.on' : 'transfers.adding.off') : (definition.multiple ? chosenOf(value) : [value]).map((choice) => translated.choiceTitles?.[choice] ?? choice).join(', ')
    return { key, title: translated.title, value: shown }
  })
})
const writeModeText = computed(() => writeModes.find((mode) => mode.value === props.job?.writeMode)?.label ?? props.job?.writeMode)

// One that failed can start over with another resolver that takes its link, such as BitTorrent where Real-Debrid refused a
// torrent: only when the user says so, never by itself
const others = ref<string[]>([])
const isStuck = computed(() => props.job?.state === 'Failed' || waiting.value !== null)
watch(
  [open, () => props.job?.id, isStuck, () => props.job?.resolver],
  async () => {
    others.value = []
    const job = props.job
    if (!open.value || !job || !isStuck.value) return
    const names = (await resolvers.find([job.reference]).catch(() => []))[0]?.names ?? []
    if (props.job?.id === job.id) others.value = names.filter((name) => name !== job.resolver)
  },
  { immediate: true },
)
const switching = ref(false)
async function retryWith(name: string): Promise<void> {
  if (!props.job) return
  switching.value = true
  try {
    await transfers.setResolver(props.job.id, name)
  } catch (error) {
    toast.add({ color: 'error', icon: 'i-lucide-circle-x', title: t('transfers.details.failed'), description: error instanceof NaqelError ? error.message : String(error) })
  } finally {
    switching.value = false
  }
}

// The jobs it's linked to: those its finished files continued as, such as a torrent, and the one it continues
const linked = (ids: string | undefined) =>
  (ids ?? '')
    .split(',')
    .filter(Boolean)
    .map((id) => ({ id, job: transfers.get(id) }))
const continuedAs = computed(() => linked(props.job?.data.continuedAs))
const continuedFrom = computed(() => linked(props.job?.data.continuedFrom))
const share = computed(() => (props.job ? (isDone(props.job.state) ? 100 : percent(props.job.progress.transferred, props.job.progress.total)) : null))

async function save(what: 'limits' | 'labels'): Promise<void> {
  if (!props.job) return
  saving.value = what
  try {
    if (what === 'limits') {
      await transfers.setLimits(props.job.id, { maxBytesPerSecond: (speed.value ?? 0) * 1000, maxConnections: connections.value || null })
    } else {
      await transfers.setLabels(props.job.id, labels.value)
    }
    toast.add({ color: 'success', icon: 'i-lucide-circle-check', title: what === 'limits' ? t('transfers.details.limitsChanged') : t('transfers.details.labelsSaved') })
  } catch (error) {
    toast.add({ color: 'error', icon: 'i-lucide-circle-x', title: t('transfers.details.failed'), description: error instanceof NaqelError ? error.message : String(error) })
  } finally {
    saving.value = null
  }
}

async function copy(): Promise<void> {
  if (!props.job) return
  await copyText(props.job.reference)
  toast.add({ color: 'success', icon: 'i-lucide-copy', title: t('transfers.linkCopied') })
}
</script>

<template>
  <USlideover v-model:open="open" :title="name" :description="job ? statusText(job) : undefined" :side="dir === 'rtl' ? 'left' : 'right'" :ui="{ content: 'sm:max-w-xl' }">
    <template #body>
      <div v-if="job" class="details" data-testid="details">
        <UTabs
          v-if="tabs.groups.length > 0"
          v-model="tab"
          :items="tabItems"
          :content="false"
          size="sm"
          variant="link"
          :ui="{ trigger: 'px-2 sm:px-3', label: 'font-medium' }"
          :aria-label="t('transfers.details.views')"
          data-testid="details-tabs"
        />
        <section v-if="shownGroup" class="details__section" :data-group="shownGroup.key">
          <PluginBlocks :blocks="shownGroup.blocks" :plugin-id="pluginId" :alone="shownGroup.blocks.length === 1" />
          <p v-if="viewError" class="details__muted" data-testid="view-error">{{ t('transfers.details.viewStale', { reason: viewError }) }}</p>
        </section>
        <template v-else>
          <section class="details__section">
            <div class="details__status">
              <StatusMarker :tone="stateTone(job.state)" :label="statusText(job)" :turning="stateTone(job.state) === 'accent'" size="sm" />
              <span class="tabular details__muted">
                {{
                  job.progress.total === null
                    ? bytes(job.progress.transferred)
                    : t('transfers.row.sizeOf', { transferred: bytes(job.progress.transferred), total: bytes(job.progress.total) })
                }}
                <template v-if="job.state === 'Transferring' && job.progress.rate > 0">
                  · {{ rate(job.progress.rate) }}<template v-if="remaining(job.progress.transferred, job.progress.total, job.progress.rate)">
                    · {{ t('duration.left', { duration: remaining(job.progress.transferred, job.progress.total, job.progress.rate) }) }}</template
                  ></template
                >
              </span>
            </div>
            <ProgressLine
              v-if="!isDone(job.state)"
              :value="share === null && isRunning(job.state) ? null : Math.floor(share ?? 0)"
              :state="job.state === 'Failed' ? 'failed' : isRunning(job.state) ? 'moving' : 'paused'"
              :label="name"
            />
            <!-- Why it failed, or why it waits and until when -->
            <UAlert
              v-if="job.error"
              :color="waiting ? 'warning' : 'error'"
              variant="subtle"
              :icon="waiting ? 'i-lucide-clock' : 'i-lucide-circle-x'"
              :title="translatePluginMessage(engines.pluginOf(job.engine), job.error.key, job.error.message, job.error.arguments)"
              :description="
                waiting
                  ? t('transfers.details.nextTry', { time: absoluteTime(waiting) })
                  : t(job.error.isTransient ? 'transfers.details.errorKindTransient' : 'transfers.details.errorKind', { kind: t(`errorKinds.${job.error.kind}`) })
              "
              data-testid="job-error"
            />
            <div v-if="others.length > 0" class="details__others" data-testid="other-resolvers">
              <AppButton v-for="other in others" :key="other" kind="secondary" size="sm" icon="i-lucide-refresh-cw" :loading="switching" @click="retryWith(other)">
                {{ t('transfers.details.retryWith', { resolver: resolvers.titleOf(other) }) }}
              </AppButton>
            </div>
            <UAlert
              v-if="job.data.handOverProblem"
              color="warning"
              variant="subtle"
              icon="i-lucide-triangle-alert"
              :title="t('transfers.details.handOverProblem')"
              :description="job.data.handOverProblem"
              data-testid="hand-over-problem"
            />
          </section>

          <dl class="details__facts">
            <div class="details__fact details__fact--wide">
              <dt>{{ t('transfers.details.from') }}</dt>
              <dd class="details__link">
                <bdi class="numeric">{{ job.reference }}</bdi>
                <AppButton kind="quiet" icon="i-lucide-copy" size="xs" :aria-label="t('transfers.details.copyLink')" @click="copy" />
              </dd>
            </div>
            <div class="details__fact details__fact--wide">
              <dt>{{ t('transfers.details.to') }}</dt>
              <dd><bdi class="numeric">{{ job.destination }}</bdi><span v-if="job.data.byRules" class="details__by-rules"> · {{ t('transfers.adding.byRules') }}</span></dd>
            </div>
            <div class="details__fact">
              <dt>{{ t('transfers.details.direction') }}</dt>
              <dd>{{ ways[direction(job)].label }}</dd>
            </div>
            <!-- Naqel's own engine writes each file as the transfer says; another, such as BitTorrent, its own way -->
            <template v-if="job.engine === 'naqel'">
              <div class="details__fact">
                <dt>{{ t('transfers.details.whenThere') }}</dt>
                <dd data-testid="write-mode">{{ writeModeText }}</dd>
              </div>
            </template>
            <div class="details__fact">
              <dt>{{ t('transfers.details.added') }}</dt>
              <dd>{{ absoluteTime(new Date(job.added)) }}</dd>
            </div>
            <template v-if="job.completed">
              <div class="details__fact">
                <dt>{{ t('transfers.details.completed') }}</dt>
                <dd>{{ absoluteTime(new Date(job.completed)) }}</dd>
              </div>
            </template>
            <!-- A plugin that added it itself, rather than the user -->
            <template v-if="job.data.addedBy">
              <div class="details__fact">
                <dt>{{ t('transfers.details.addedBy') }}</dt>
                <dd data-testid="added-by">{{ plugins.nameOf(job.data.addedBy) }}</dd>
              </div>
            </template>
            <div class="details__fact">
              <dt>{{ t('transfers.details.resolver') }}</dt>
              <dd data-testid="resolver">{{ resolvers.titleOf(job.resolver) }}</dd>
            </div>
            <!-- Most resolvers are an engine's own -->
            <div v-if="job.engine !== job.resolver" class="details__fact">
              <dt>{{ t('transfers.details.engine') }}</dt>
              <dd data-testid="engine">{{ engines.titleOf(job.engine) }}</dd>
            </div>
            <!-- What it chose for itself in New, such as a video's quality -->
            <template v-for="setting in chosenSettings" :key="setting.key">
              <div class="details__fact">
                <dt>{{ setting.title }}</dt>
                <dd :data-setting="setting.key">{{ setting.value }}</dd>
              </div>
            </template>
            <!-- What its engine says about it, such as a torrent's peers and ratio -->
            <template v-for="fact in job.progress.facts" :key="fact.key">
              <div class="details__fact">
                <dt>{{ factTitle(fact, engines.pluginOf(job.engine)) }}</dt>
                <dd class="tabular" :data-fact="fact.key">{{ factValue(fact, engines.pluginOf(job.engine)) }}</dd>
              </div>
            </template>
            <template
              v-for="link in [
                { key: 'continuedAs', testid: 'continued-as', jobs: continuedAs },
                { key: 'continues', testid: 'continues', jobs: continuedFrom },
              ]"
              :key="link.key"
            >
              <template v-if="link.jobs.length > 0">
                <div class="details__fact details__fact--wide">
                  <dt>{{ t(`transfers.details.${link.key}`) }}</dt>
                  <dd class="details__linked" :data-testid="link.testid">
                    <template v-for="other in link.jobs" :key="other.id">
                      <AppButton kind="accent-link" v-if="other.job" class="p-0" @click="emit('show', other.id)">{{ jobName(other.job) }}</AppButton>
                      <span v-else class="details__gone">{{ t('transfers.details.removed') }}</span>
                    </template>
                  </dd>
                </div>
              </template>
            </template>
          </dl>

          <!-- What its engine shows of it in no group, with its own -->
          <PluginBlocks v-if="tabs.rest.length > 0" :blocks="tabs.rest" :plugin-id="pluginId" />

          <section class="details__section">
            <h3 class="details__heading">{{ t('transfers.details.limits') }}</h3>
            <form class="details__limits" @submit.prevent="save('limits')">
              <UFormField :label="t('transfers.details.speedLimit')">
                <UInputNumber v-model="speed" :min="0" :placeholder="t('transfers.details.none')" class="w-full" />
              </UFormField>
              <UFormField :label="t('transfers.details.connections')">
                <UInputNumber v-model="connections" :min="1" :max="32" :placeholder="t('transfers.details.default')" class="w-full" />
              </UFormField>
              <AppButton kind="secondary" type="submit" :loading="saving === 'limits'" class="details__apply">{{ t('transfers.details.applyLimits') }}</AppButton>
            </form>
          </section>

          <section class="details__section">
            <h3 class="details__heading">{{ t('transfers.details.labels') }}</h3>
            <!-- Not a form: Enter adds a label to the field, and only Save saves them -->
            <div class="details__row">
              <UInputTags v-model="labels" dir="auto" :placeholder="t('transfers.details.addLabel')" :aria-label="t('transfers.details.labels')" class="flex-1" />
              <AppButton kind="secondary" :loading="saving === 'labels'" @click="save('labels')">{{ t('transfers.details.save') }}</AppButton>
            </div>
          </section>

          <section v-if="job.progress.files.length" class="details__section">
            <h3 class="details__heading">{{ t('transfers.details.files', { count: job.progress.files.length }) }}</h3>
            <ul class="details__files">
              <li v-for="file in job.progress.files" :key="file.path + file.name" class="details__file">
                <div class="details__file-head">
                  <bdi class="details__file-name">{{ file.path ? `${file.path}/${file.name}` : file.name }}</bdi>
                  <span class="tabular details__muted">{{ file.length === null ? bytes(file.transferred) : t('transfers.row.sizeOf', { transferred: bytes(file.transferred), total: bytes(file.length) }) }}</span>
                </div>
                <ProgressLine
                  v-if="!file.done"
                  :value="Math.floor(percent(file.transferred, file.length) ?? 0)"
                  :state="job.state === 'Failed' ? 'failed' : isRunning(job.state) ? 'moving' : 'paused'"
                  :label="file.name"
                />
                <ol v-if="file.parts.length > 1" class="details__parts" :aria-label="t('transfers.details.parts', { name: file.name })">
                  <li v-for="(part, index) in file.parts" :key="part.start" class="tabular">
                    {{
                      part.length === null
                        ? t('transfers.details.part', { number: index + 1, from: bytes(part.start), state: t(`partStates.${part.state}`), transferred: bytes(part.transferred) })
                        : t('transfers.details.partTo', {
                            number: index + 1,
                            from: bytes(part.start),
                            to: bytes(part.start + part.length),
                            state: t(`partStates.${part.state}`),
                            transferred: bytes(part.transferred),
                          })
                    }}
                  </li>
                </ol>
              </li>
            </ul>
          </section>
        </template>
      </div>
    </template>
    <template #footer>
      <div v-if="job" class="details__actions">
        <AppButton v-if="serviceFor(job)" icon="i-lucide-log-in" :ui="{ leadingIcon: 'rtl:-scale-x-100' }" @click="emit('signIn')">{{ t('transfers.row.signIn') }}</AppButton>
        <AppButton kind="secondary" v-if="canPause(job.state)" icon="i-lucide-pause" @click="transfers.pause(job.id)">{{ t('transfers.details.pause') }}</AppButton>
        <AppButton kind="secondary" v-else-if="canResume(job.state)" :icon="job.state === 'Failed' ? 'i-lucide-rotate-ccw' : 'i-lucide-play'" @click="transfers.resume(job.id)">
          {{ job.state === 'Failed' ? t('transfers.details.retry') : t('transfers.details.resume') }}
        </AppButton>
        <AppButton kind="secondary" v-if="waiting" icon="i-lucide-rotate-ccw" @click="transfers.resume(job.id)">{{ t('transfers.details.retryNow') }}</AppButton>
        <AppButton kind="danger-quiet" icon="i-lucide-trash-2" class="ms-auto" @click="emit('remove')">{{ t('transfers.details.remove') }}</AppButton>
      </div>
    </template>
  </USlideover>
</template>

<style scoped>
.details__linked {
  display: flex;
  flex-direction: column;
  align-items: flex-start;
  gap: var(--space-1);
  min-width: 0;
}
.details__gone {
  color: var(--color-text-muted);
}
.details {
  display: flex;
  flex-direction: column;
  gap: var(--space-6);
}
.details__section {
  display: flex;
  flex-direction: column;
  gap: var(--space-3);
}
.details__others {
  display: flex;
  flex-wrap: wrap;
  gap: var(--space-2);
}
.details__status {
  display: flex;
  align-items: center;
  gap: var(--space-3);
}
.details__muted {
  color: var(--color-text-muted);
  font-size: var(--text-xs);
}
.details__facts {
  display: grid;
  grid-template-columns: repeat(auto-fill, minmax(var(--fact-min-width), 1fr));
  gap: var(--space-3) var(--space-4);
  margin: 0;
}
.details__fact {
  min-width: 0;
}
.details__fact--wide {
  grid-column: 1 / -1;
}
.details__facts dt {
  color: var(--color-text-muted);
  font-size: var(--text-xs);
}
.details__facts dd {
  margin: 0;
  min-width: 0;
  overflow-wrap: anywhere;
}
.details__link {
  display: flex;
  align-items: flex-start;
  gap: var(--space-1);
}
.details__heading {
  font-size: var(--text-sm);
  font-weight: var(--weight-semibold);
}
.details__row {
  display: flex;
  align-items: flex-start;
  gap: var(--space-3);
  flex-wrap: wrap;
}
.details__limits {
  display: grid;
  grid-template-columns: 1fr 1fr auto;
  align-items: end;
  gap: var(--space-3);
}
@media (max-width: 639px) {
  .details__limits {
    grid-template-columns: 1fr 1fr;
  }
  .details__apply {
    grid-column: 2;
    justify-self: end;
  }
}
.details__files,
.details__parts {
  margin: 0;
  padding: 0;
  list-style: none;
}
.details__file {
  display: flex;
  flex-direction: column;
  gap: var(--space-1);
  padding: var(--space-2) 0;
  border-bottom: var(--line-thin) solid var(--color-border);
}
.details__file-head {
  display: flex;
  justify-content: space-between;
  gap: var(--space-3);
}
.details__file-name {
  overflow-wrap: anywhere;
}
.details__parts {
  display: grid;
  grid-template-columns: repeat(auto-fill, minmax(var(--card-min-width), 1fr));
  gap: 0 var(--space-4);
  color: var(--color-text-muted);
  font-size: var(--text-xs);
}
.details__actions {
  display: flex;
  gap: var(--space-2);
  width: 100%;
}
</style>
