<script setup lang="ts">
import { useToast } from '@nuxt/ui/composables'
import { computed, ref, watch } from 'vue'
import { useI18n } from 'vue-i18n'
import type { TransferInfo } from '../../api/client'
import { useTransferView } from '../../composables/useTransferView'
import { useTransfer } from '../../composables/useTransfer'
import { useTransferActions } from '../../composables/useTransferActions'
import { joinParts } from '../../i18n'
import { translatePlugin, translateSetting } from '../../i18n/plugins'
import { placeOf } from '../../lib/destinations'
import { locationTitle } from '../../lib/locations'
import { messageOf } from '../../lib/errors'
import { factTitle, factValue } from '../../lib/facts'
import { absoluteTime, bytes, isMagnet, isRunning, transferName, magnetText, percent, percentParts, stateTone, statusText } from '../../lib/format'
import { groupLooks } from '../../lib/groups'
import { writeModes } from '../../lib/transfers'
import { segmentsOf } from '../../lib/parts'
import { chosenOf } from '../../lib/settings'
import { hasSingleContent, tabsOf } from '../../lib/views'
import { useEngines } from '../../stores/engines'
import { usePlugins } from '../../stores/plugins'
import { useResolvers } from '../../stores/resolvers'
import { useTransfers } from '../../stores/transfers'
import LabelField from '../common/LabelField.vue'
import ProgressLine from '../common/ProgressLine.vue'
import StatusMarker from '../common/StatusMarker.vue'
import PluginBlocks from '../views/PluginBlocks.vue'

// A transfer in full: what can be done with it, how far it is, in its parts, why it failed or waits; its link, where it goes and
// when, its limits and labels, and its files; and what its engine shows of it as it is now, for one that has views, such as a
// torrent's peers and trackers, a tab for each of its groups beside the overview, asked for again while it's open
const props = defineProps<{ transfer: TransferInfo }>()
const actions = useTransferActions()
const store = useTransfers()
const engines = useEngines()
const resolvers = useResolvers()
const plugins = usePlugins()
const toast = useToast()
const { t } = useI18n()
const { name, group, typeText, pluginId, done, share, size, speed, left, bar, waiting, held, failure, main } = useTransfer(() => props.transfer)
const tone = computed(() => groupLooks[group.value].tone ?? 'plain')

// The fields start from the transfer as it is when it's opened, and don't jump while being edited: only another transfer resets
// them, not the transfer's progress
const speedLimit = ref<number | null>(null)
const connections = ref<number | null>(null)
const labels = ref<string[]>([])
const saving = ref<'limits' | 'labels' | null>(null)
// What's typed is in its field's value only once the field is left, but can be saved at once
const typedIn = ref<'limits' | 'labels' | null>(null)
const limitsOf = (transfer: TransferInfo) => ({ speedLimit: transfer.limits.maxBytesPerSecond > 0 ? Math.round(transfer.limits.maxBytesPerSecond / 1000) : null, connections: transfer.limits.maxConnections || null })
watch(
  () => props.transfer.id,
  () => {
    const limits = limitsOf(props.transfer)
    speedLimit.value = limits.speedLimit
    connections.value = limits.connections
    labels.value = [...props.transfer.labels]
    typedIn.value = null
    tab.value = 'overview'
  },
)
const tab = ref('overview')
speedLimit.value = limitsOf(props.transfer).speedLimit
connections.value = limitsOf(props.transfer).connections
labels.value = [...props.transfer.labels]
const limitsChanged = computed(() => {
  const limits = limitsOf(props.transfer)
  return (speedLimit.value || null) !== limits.speedLimit || (connections.value || null) !== limits.connections
})
const labelsChanged = computed(() => labels.value.join('\n') !== props.transfer.labels.join('\n'))

async function save(what: 'limits' | 'labels'): Promise<void> {
  saving.value = what
  try {
    if (what === 'limits') {
      await store.setLimits(props.transfer.id, { maxBytesPerSecond: (speedLimit.value ?? 0) * 1000, maxConnections: connections.value || null })
    } else {
      await store.setLabels(props.transfer.id, labels.value)
    }
    typedIn.value = null
    toast.add({ color: 'success', icon: 'i-lucide-circle-check', title: what === 'limits' ? t('transfers.details.limitsChanged') : t('transfers.details.labelsSaved') })
  } catch (error) {
    toast.add({ color: 'error', icon: 'i-lucide-circle-x', title: t('transfers.details.failed'), description: messageOf(error) })
  } finally {
    saving.value = null
  }
}

// The engine's view of it, its groups as tabs, a tab that goes, as the view changes, back to the overview
const hasViews = computed(() => engines.all.find((each) => each.name === props.transfer.engine)?.capabilities.transferViews === true)
const { view: liveView, error: viewError } = useTransferView(
  computed(() => props.transfer.id),
  computed(() => hasViews.value),
)
const tabs = computed(() => tabsOf(liveView.value))
const tabItems = computed(() => [
  { label: t('transfers.details.overview'), value: 'overview' },
  ...tabs.value.groups.map((each) => ({ label: translatePlugin(pluginId.value, `groups.${each.key}.title`, each.title), value: `group:${each.key}` })),
])
const shownGroup = computed(() => tabs.value.groups.find((each) => `group:${each.key}` === tab.value) ?? null)
watch(shownGroup, (now) => {
  if (!now && tab.value !== 'overview') tab.value = 'overview'
})

// Its one file's parts, in the order they're in it; those of several files are in their bars
const parts = computed(() => {
  const { files } = props.transfer.progress
  const all = files.length === 1 ? [...files[0]!.parts].sort((a, b) => a.start - b.start) : []
  return all.length > 1 ? all : []
})
const barState = computed(() => (props.transfer.state === 'Failed' ? 'failed' : isRunning(props.transfer.state) ? 'moving' : 'paused'))

// Its own settings, in its engine's plugin's words, as its engine defines them (one it no longer does, as kept), but for
// the files chosen, which are those listed below
const chosenSettings = computed(() => {
  const definitions = resolvers.transferSettingsOf(props.transfer.resolver)
  return Object.entries(props.transfer.settings)
    .filter(([key]) => key !== 'files')
    .map(([key, value]) => {
      const definition = definitions.find((each) => each.key === key)
      if (!definition) return { key, title: key, value }
      const translated = translateSetting(definition, resolvers.wordsOf(props.transfer.resolver), 'transferSettings')
      const shown = definition.kind === 'Boolean' ? t(value === 'true' ? 'transfers.adding.on' : 'transfers.adding.off') : (definition.multiple ? chosenOf(value) : [value]).map((choice) => translated.choiceTitles?.[choice] ?? choice).join(', ')
      return { key, title: translated.title, value: shown }
    })
})
const writeModeText = computed(() => writeModes.find((mode) => mode.value === props.transfer.writeMode)?.label ?? props.transfer.writeMode)
// Where it saves, in a location as a link to its files, and the folder in it
const place = computed(() => placeOf(props.transfer.destination))

// One that failed can start over with another resolver that takes its link, such as BitTorrent where Real-Debrid refused a
// torrent: only when the user says so, never by itself
const others = ref<string[]>([])
const isStuck = computed(() => props.transfer.state === 'Failed' || waiting.value !== null)
watch(
  [() => props.transfer.id, isStuck, () => props.transfer.resolver],
  async () => {
    others.value = []
    const { id, source, resolver } = props.transfer
    if (!isStuck.value) return
    const names = (await resolvers.find([source]).catch(() => []))[0]?.names ?? []
    if (props.transfer.id === id) others.value = names.filter((each) => each !== resolver)
  },
  { immediate: true },
)
const switching = ref(false)
async function retryWith(resolver: string): Promise<void> {
  switching.value = true
  try {
    await store.setResolver(props.transfer.id, resolver)
  } catch (error) {
    toast.add({ color: 'error', icon: 'i-lucide-circle-x', title: t('transfers.details.failed'), description: messageOf(error) })
  } finally {
    switching.value = false
  }
}

// The transfers it's linked to: those its finished files continued as, such as a torrent, and the one it continues
const linked = (ids: string[]) => ids.map((id) => ({ id, transfer: store.get(id) }))
const links = computed(() =>
  [
    { key: 'continuedAs', testid: 'continued-as', transfers: linked(props.transfer.continuedAs) },
    { key: 'continues', testid: 'continues', transfers: linked(props.transfer.continuedFrom ? [props.transfer.continuedFrom] : []) },
  ].filter((link) => link.transfers.length > 0),
)
</script>

<template>
  <header class="head" :class="`head--${tone}`">
    <div class="head__title">
      <h2 class="head__name headline shortened line-clamp-4" dir="auto" :title="name">{{ name }}</h2>
      <AppButton kind="quiet" square icon="i-lucide-x" :aria-label="t('transfers.details.close')" @click="actions.close" />
    </div>
    <div class="head__actions">
      <div class="head__first">
        <AppButton v-if="main" :kind="main.needed ? 'attention' : 'primary'" :icon="main.icon" @click="main.run">{{ main.label }}</AppButton>
        <AppButton kind="secondary" square icon="i-lucide-link" :aria-label="t('transfers.details.copyLink')" :title="t('transfers.details.copyLink')" @click="actions.copyLink(transfer)" />
      </div>
      <AppButton kind="danger-quiet" icon="i-lucide-trash-2" :title="t('transfers.details.remove')" @click="actions.askRemove([transfer])"><span class="head__label">{{ t('transfers.details.remove') }}</span></AppButton>
    </div>
  </header>

  <section class="now" :class="`now--${tone}`">
    <div class="now__line">
      <StatusMarker v-if="done || share === null" :tone="stateTone(transfer.state)" :label="statusText(transfer)" :busy="stateTone(transfer.state) === 'accent'" />
      <p v-else class="now__share headline">
        <template v-for="(part, index) in percentParts(share)" :key="index"><span v-if="part.sign" class="now__sign">{{ part.text }}</span><template v-else>{{ part.text }}</template></template>
      </p>
      <p class="now__how">
        <span v-if="!done && share !== null" class="now__speed">{{ joinParts(speed || statusText(transfer), left) }}</span>
        <span class="now__size">{{ size }}</span>
      </p>
    </div>
    <ProgressLine v-if="bar" v-bind="bar" size="lg" :label="name" />
    <template v-if="parts.length > 0 && !done">
      <h3 class="now__heading">{{ t('transfers.details.parts') }}</h3>
      <ol class="now__parts">
        <li v-for="part in parts" :key="part.start" class="part" :data-state="part.state">
          <span class="part__where">{{ part.length === null ? t('transfers.details.partFrom', { from: bytes(part.start) }) : t('transfers.details.partRange', { from: bytes(part.start), to: bytes(part.start + part.length) }) }}</span>
          <ProgressLine
            size="sm"
            :value="Math.floor(percent(part.transferred, part.length) ?? 0)"
            :state="part.state === 'Failed' ? 'failed' : part.state === 'Running' || part.state === 'Done' ? 'moving' : 'paused'"
            :label="t(`partStates.${part.state}`)"
          />
          <span class="part__done">{{ part.state === 'Retrying' || part.state === 'Failed' ? t(`partStates.${part.state}`) : bytes(part.transferred) }}</span>
        </li>
      </ol>
    </template>
  </section>

  <div v-if="transfer.error || transfer.followUpProblem || others.length > 0" class="why">
    <!-- Why it failed, or why it waits and until when -->
    <UAlert
      v-if="transfer.error"
      :color="held ? 'warning' : 'error'"
      variant="subtle"
      :icon="held ? 'i-lucide-clock' : 'i-lucide-circle-alert'"
      :title="failure"
      :description="
        waiting
          ? t('transfers.details.nextTry', { time: absoluteTime(waiting) })
          : held
            ? undefined
            : t(transfer.error.isTransient ? 'transfers.details.errorKindTransient' : 'transfers.details.errorKind', { kind: t(`errorKinds.${transfer.error.kind}`) })
      "
      data-testid="transfer-error"
    />
    <div v-if="others.length > 0" class="why__others" data-testid="other-resolvers">
      <AppButton v-for="other in others" :key="other" kind="secondary" size="sm" icon="i-lucide-refresh-cw" :loading="switching" @click="retryWith(other)">
        {{ t('transfers.details.retryWith', { resolver: resolvers.titleOf(other) }) }}
      </AppButton>
    </div>
    <UAlert
      v-if="transfer.followUpProblem"
      color="warning"
      variant="subtle"
      icon="i-lucide-triangle-alert"
      :title="t('transfers.details.followUpProblem')"
      :description="transfer.followUpProblem"
      data-testid="hand-over-problem"
    />
  </div>

  <UTabs
    v-if="tabs.groups.length > 0"
    v-model="tab"
    :items="tabItems"
    :content="false"
    size="sm"
    variant="link"
    :ui="{ list: 'px-3 overflow-x-auto', trigger: 'shrink-0 px-2 sm:px-3', label: 'font-medium' }"
    :aria-label="t('transfers.details.sections')"
    data-testid="details-tabs"
  />
  <section v-if="shownGroup" class="part-of part-of--first" :data-group="shownGroup.key">
    <PluginBlocks :blocks="shownGroup.blocks" :plugin-id="pluginId" :alone="hasSingleContent(shownGroup.blocks)" />
    <p v-if="viewError" class="stale" data-testid="view-error">{{ t('transfers.details.viewStale', { reason: viewError }) }}</p>
  </section>
  <template v-else>
    <section class="part-of" :class="{ 'part-of--first': tabs.groups.length > 0 }">
      <h3 v-if="tabs.groups.length === 0" class="part-of__heading headline">{{ t('transfers.details.overview') }}</h3>
      <dl class="facts">
        <div class="facts__fact facts__fact--wide">
          <dt>{{ t('transfers.details.from') }}</dt>
          <dd class="shortened line-clamp-3" dir="auto" :title="transfer.source" data-testid="from">{{ isMagnet(transfer.source) ? magnetText(transfer.source) : transfer.source }}</dd>
        </div>
        <div class="facts__fact facts__fact--wide">
          <dt>{{ t('transfers.details.to') }}</dt>
          <dd>
            <template v-if="place"
              ><RouterLink :to="{ name: 'location-files', params: { name: place.name }, query: place.folder ? { path: place.folder } : {} }" class="facts__link"><bdi>{{ locationTitle(place.name) }}</bdi></RouterLink
              ><template v-if="place.folder"> / <bdi>{{ place.folder }}</bdi></template></template
            ><bdi v-else>{{ transfer.destination }}</bdi
            ><span v-if="transfer.byRules" class="facts__by-rules"> · {{ t('transfers.details.byRules') }}</span>
          </dd>
        </div>
        <div class="facts__fact">
          <dt>{{ t('transfers.details.type') }}</dt>
          <dd>{{ typeText }}</dd>
        </div>
        <div class="facts__fact">
          <dt>{{ t('transfers.details.resolver') }}</dt>
          <dd data-testid="resolver">{{ resolvers.titleOf(transfer.resolver) }}</dd>
        </div>
        <!-- Most resolvers are an engine's own -->
        <div v-if="transfer.engine !== transfer.resolver" class="facts__fact">
          <dt>{{ t('transfers.details.engine') }}</dt>
          <dd data-testid="engine">{{ engines.titleOf(transfer.engine) }}</dd>
        </div>
        <div class="facts__fact">
          <dt>{{ t('transfers.details.added') }}</dt>
          <dd>{{ absoluteTime(new Date(transfer.added)) }}</dd>
        </div>
        <div v-if="transfer.completed" class="facts__fact">
          <dt>{{ t('transfers.details.completed') }}</dt>
          <dd>{{ absoluteTime(new Date(transfer.completed)) }}</dd>
        </div>
        <!-- Naqel's own engine writes each file as the transfer says; another, such as BitTorrent, its own way -->
        <div v-if="transfer.engine === 'naqel'" class="facts__fact">
          <dt>{{ t('transfers.details.whenThere') }}</dt>
          <dd data-testid="write-mode">{{ writeModeText }}</dd>
        </div>
        <!-- A plugin that added it itself, rather than the user -->
        <div v-if="transfer.addedBy" class="facts__fact">
          <dt>{{ t('transfers.details.addedBy') }}</dt>
          <dd data-testid="added-by">{{ plugins.nameOf(transfer.addedBy) }}</dd>
        </div>
        <!-- What it chose for itself as it was added, such as a video's quality -->
        <div v-for="setting in chosenSettings" :key="setting.key" class="facts__fact">
          <dt>{{ setting.title }}</dt>
          <dd :data-setting="setting.key">{{ setting.value }}</dd>
        </div>
        <!-- What its engine says about it, such as a torrent's peers and ratio -->
        <div v-for="fact in transfer.progress.facts" :key="fact.key" class="facts__fact">
          <dt>{{ factTitle(fact, pluginId) }}</dt>
          <dd :data-fact="fact.key">{{ factValue(fact, pluginId) }}</dd>
        </div>
        <div v-for="link in links" :key="link.key" class="facts__fact facts__fact--wide">
          <dt>{{ t(`transfers.details.${link.key}`) }}</dt>
          <dd class="facts__linked" :data-testid="link.testid">
            <template v-for="other in link.transfers" :key="other.id">
              <AppButton v-if="other.transfer" kind="accent-link" class="p-0" @click="actions.open(other.id)">{{ transferName(other.transfer) }}</AppButton>
              <span v-else class="facts__gone">{{ t('transfers.details.removed') }}</span>
            </template>
          </dd>
        </div>
      </dl>
    </section>

    <!-- What its engine shows of it in no group, with its own -->
    <section v-if="tabs.rest.length > 0" class="part-of"><PluginBlocks :blocks="tabs.rest" :plugin-id="pluginId" /></section>

    <section v-if="transfer.progress.files.length > 1" class="part-of">
      <h3 class="part-of__heading headline">{{ t('transfers.details.files', { count: transfer.progress.files.length }) }}</h3>
      <ul class="files">
        <li v-for="file in transfer.progress.files" :key="file.path + file.name" class="files__file">
          <div class="files__head">
            <span class="files__name"><bdi>{{ file.path ? `${file.path}/${file.name}` : file.name }}</bdi></span>
            <span class="files__size">{{ file.skipped ? t('transfers.row.skipped') : file.length === null || file.done ? bytes(file.transferred) : t('transfers.row.sizeOf', { transferred: bytes(file.transferred), total: bytes(file.length) }) }}</span>
          </div>
          <ProgressLine v-if="!file.done" size="sm" :value="Math.floor(percent(file.transferred, file.length) ?? 0)" :segments="segmentsOf({ progress: { ...transfer.progress, files: [file] } })" :state="barState" :label="file.name" />
        </li>
      </ul>
    </section>

    <section v-if="transfer.state !== 'Completed'" class="part-of">
      <h3 class="part-of__heading headline">{{ t('transfers.details.limits') }}</h3>
      <form class="limits fields-beside" @input="typedIn = 'limits'" @submit.prevent="save('limits')">
        <UFormField class="field--half" :label="t('transfers.details.speedLimit')">
          <UInputNumber v-model="speedLimit" :min="0" :placeholder="t('transfers.details.none')" class="w-full" />
        </UFormField>
        <UFormField class="field--half" :label="t('transfers.details.connections')">
          <UInputNumber v-model="connections" :min="1" :max="32" :placeholder="t('transfers.details.default')" class="w-full" />
        </UFormField>
        <AppButton v-if="limitsChanged || typedIn === 'limits'" kind="secondary" type="submit" :loading="saving === 'limits'" class="limits__apply">{{ t('transfers.details.applyLimits') }}</AppButton>
      </form>
    </section>

    <section class="part-of">
      <h3 class="part-of__heading headline">{{ t('transfers.details.labels') }}</h3>
      <!-- Not a form: Enter adds a label to the field, and only Save saves them -->
      <div class="labels" @input="typedIn = 'labels'">
        <LabelField v-model="labels" :aria-label="t('transfers.details.labels')" />
        <AppButton v-if="labelsChanged || typedIn === 'labels'" kind="secondary" :loading="saving === 'labels'" @click="save('labels')">{{ t('transfers.details.save') }}</AppButton>
      </div>
    </section>
  </template>
</template>

<style scoped>
/* In its own direction, so it's shortened at its end, and no wider than its words, so it's at the side the page's are */
.shortened {
  width: fit-content;
  max-width: 100%;
}
/* What it is and what to do about it, in the colour of its group */
.head {
  container: details / inline-size;
  display: flex;
  flex-direction: column;
  gap: var(--space-3);
  padding: var(--space-4) var(--space-5);
  border-bottom: var(--line-thin) solid var(--color-border);
  background: var(--color-surface-strip);
}
.head--danger {
  border-color: var(--color-danger-border);
  background: var(--color-danger-strip);
}
.head--accent {
  background: var(--color-accent-strip);
}
.head--info {
  background: var(--color-info-strip);
}
.head__title {
  display: flex;
  align-items: flex-start;
  justify-content: space-between;
  gap: var(--space-2);
}
.head__name {
  min-width: 0;
  padding-top: var(--space-1);
  font-size: var(--text-lg);
  overflow-wrap: anywhere;
}
/* One line whatever the first button says, removing at its end: as an icon by the panel's width, never by the words */
.head__actions,
.head__first {
  display: flex;
  justify-content: space-between;
  gap: var(--space-2);
}
.head__first {
  min-width: 0;
}
@container details (max-width: 459px) {
  .head__label {
    position: absolute;
    overflow: hidden;
    clip-path: inset(50%);
  }
}
/* How far it is, in its parts */
.now {
  display: flex;
  flex-direction: column;
  gap: var(--space-3);
  margin: var(--space-5) var(--space-5) 0;
  padding: var(--space-4);
  border: var(--line-thin) solid var(--color-border);
  border-radius: var(--radius-lg);
  background: var(--color-surface-strip);
}
.now--accent {
  background: var(--color-accent-strip);
}
.now__line {
  display: flex;
  align-items: flex-end;
  justify-content: space-between;
  gap: var(--space-3);
}
.now__share {
  font-size: var(--text-3xl);
  line-height: 1;
}
.now__sign {
  color: var(--color-text-muted);
  font-size: var(--text-lg);
}
.now__how {
  display: flex;
  flex-direction: column;
  text-align: end;
}
.now__speed {
  font-weight: var(--weight-semibold);
}
.now__size {
  color: var(--color-text-muted);
}
.now__heading {
  margin-top: var(--space-1);
  font-size: var(--text-sm);
  font-weight: var(--weight-semibold);
}
.now__parts {
  display: grid;
  grid-template-columns: auto minmax(0, 1fr) auto;
  gap: var(--space-2) var(--space-3);
}
.part {
  display: grid;
  grid-column: 1 / -1;
  grid-template-columns: subgrid;
  align-items: center;
  font-size: var(--text-sm);
  white-space: nowrap;
}
.part__where {
  color: var(--color-text-muted);
}
.part__done {
  font-weight: var(--weight-medium);
  text-align: end;
}
.part[data-state='Failed'] .part__done {
  color: var(--color-danger);
}
.why {
  display: flex;
  flex-direction: column;
  gap: var(--space-3);
  padding: var(--space-4) var(--space-5) 0;
}
.why__others {
  display: flex;
  flex-wrap: wrap;
  gap: var(--space-2);
}
.part-of {
  display: flex;
  flex-direction: column;
  gap: var(--space-3);
  margin-top: var(--space-5);
  padding: var(--space-4) var(--space-5) 0;
  border-top: var(--line-thin) solid var(--color-border);
}
/* Its tabs' line is above it */
.part-of--first {
  margin-top: 0;
  border-top: 0;
}
.part-of:last-child {
  padding-bottom: var(--space-6);
}
.part-of__heading {
  font-size: var(--text-base);
}
.stale {
  color: var(--color-text-muted);
  font-size: var(--text-xs);
}
.facts {
  display: grid;
  grid-template-columns: repeat(auto-fill, minmax(var(--fact-min-width), 1fr));
  gap: var(--space-3) var(--space-4);
}
.facts__fact {
  min-width: 0;
}
.facts__fact--wide {
  grid-column: 1 / -1;
}
.facts dt {
  color: var(--color-text-muted);
  font-size: var(--text-xs);
}
.facts dd {
  min-width: 0;
  font-weight: var(--weight-medium);
  overflow-wrap: anywhere;
}
.facts__link {
  color: var(--color-accent-strong);
  text-decoration: underline;
  text-underline-offset: var(--underline-offset);
}
.facts__by-rules,
.facts__gone {
  color: var(--color-text-muted);
  font-weight: var(--weight-regular);
}
.facts__linked {
  display: flex;
  flex-direction: column;
  align-items: flex-start;
  gap: var(--space-1);
}
.files {
  display: flex;
  flex-direction: column;
}
.files__file {
  display: flex;
  flex-direction: column;
  gap: var(--space-1-5);
  padding-block: var(--space-2);
}
.files__file + .files__file {
  border-top: var(--line-thin) solid var(--color-divider);
}
.files__head {
  display: flex;
  justify-content: space-between;
  gap: var(--space-3);
  font-size: var(--text-sm);
}
.files__name {
  overflow-wrap: anywhere;
}
.files__size {
  flex: none;
  color: var(--color-text-muted);
}
.limits {
  display: grid;
  grid-template-columns: repeat(2, minmax(0, 1fr));
  gap: var(--space-3);
}
.limits__apply {
  grid-column: 1 / -1;
  justify-self: end;
}
.labels {
  display: flex;
  flex-wrap: wrap;
  align-items: flex-start;
  gap: var(--space-3);
}
</style>
