<script setup lang="ts">
import type { DropdownMenuItem } from '@nuxt/ui'
import { computed, ref } from 'vue'
import { useI18n } from 'vue-i18n'
import { useLanguage } from '../../composables/useLanguage'
import { joinParts } from '../../i18n'
import type { JobInfo } from '../../api/client'
import ProgressLine from '../common/ProgressLine.vue'
import StatusMarker from '../common/StatusMarker.vue'
import { canPause, canResume } from '../../lib/actions'
import { direction, ways } from '../../lib/jobs'
import { factsLine } from '../../lib/facts'
import { useEngines } from '../../stores/engines'
import { translatePluginMessage } from '../../i18n/plugins'
import {
  absoluteTime,
  bytes,
  isDone,
  isRunning,
  jobName,
  middleTruncate,
  percentParts,
  percent,
  rate,
  relativeTime,
  remaining,
  sourceOf,
  stateText,
  stateTone,
  statusText,
  waitsUntil,
} from '../../lib/format'

// One transfer, as a line of a list with a gutter: its number in the gutter (where its check box shows on hover), its
// file, which way it goes, its state as a marker in words and colour, turning while it's at work, what it's doing, how
// far it got as a line, and what can be done with it. A design decorates it as part-list-row and part-list-number.
const props = defineProps<{ job: JobInfo; number: number; now: Date; selected: boolean; selecting: boolean; compact: boolean; asking: boolean; needsAccount: boolean }>()
const emit = defineEmits<{
  select: [selected: boolean]
  open: []
  pause: []
  resume: []
  answer: []
  signIn: []
  copy: []
  remove: [deleteData: boolean]
}>()

const { t } = useI18n()
const { dir } = useLanguage()
const name = computed(() => jobName(props.job))
// What its engine says about it, such as a torrent's peers, after what it's doing
const engines = useEngines()
const pluginId = computed(() => engines.pluginOf(props.job.engine))
const facts = computed(() => factsLine(props.job.progress.facts, pluginId.value))
// Why it failed, in the words of the plugin whose engine ran it, where they name it
const failure = computed(() =>
  props.job.error ? translatePluginMessage(pluginId.value, props.job.error.key, props.job.error.message, props.job.error.arguments) : t('transfers.row.failedWithoutWhy'),
)
const way = computed(() => ways[direction(props.job)])
const progress = computed(() => props.job.progress)
const state = computed(() => props.job.state)
const done = computed(() => isDone(state.value))
const share = computed(() => (done.value ? 100 : percent(progress.value.transferred, progress.value.total)))
const source = computed(() => sourceOf(props.job.reference))
const size = computed(() =>
  progress.value.total === null
    ? bytes(progress.value.transferred)
    : t('transfers.row.sizeOf', { transferred: bytes(progress.value.transferred), total: bytes(progress.value.total) }),
)
// Finished is never in the future, though the clock the list keeps moves on only every half minute
const completed = computed(() => (props.job.completed ? new Date(Math.min(Date.parse(props.job.completed), props.now.getTime())) : null))

// When one that was asked to come back later is tried again, never in the past, as the clock moves on only now and then
const waiting = computed(() => {
  const until = waitsUntil(props.job)
  return until && new Date(Math.max(until.getTime(), props.now.getTime()))
})

/** What the job is doing, in a few words, by state */
const meta = computed(() => {
  const parts: string[] = []
  const p = progress.value
  switch (state.value) {
    case 'Queued':
      if (waiting.value) {
        parts.push(source.value, t('transfers.row.retries', { when: relativeTime(waiting.value, props.now) }), failure.value)
        break
      }
      parts.push(t('transfers.row.queued'))
      if (p.total !== null) parts.push(bytes(p.total))
      break
    case 'Preparing':
    case 'Checking':
      parts.push(source.value, t('transfers.row.working', { state: stateText(state.value) }))
      break
    case 'Transferring':
      parts.push(source.value, size.value, rate(p.rate), remaining(p.transferred, p.total, p.rate) && t('duration.left', { duration: remaining(p.transferred, p.total, p.rate) }))
      break
    case 'NeedsAttention':
      parts.push(source.value, t('transfers.row.asking'))
      break
    case 'Paused':
      parts.push(
        source.value,
        share.value === null ? t('transfers.row.pausedAt', { size: bytes(p.transferred) }) : t('transfers.row.pausedAtShare', { share: Math.floor(share.value) / 100 }),
      )
      break
    case 'Finishing':
      parts.push(source.value, t('transfers.row.finishing'))
      break
    case 'Seeding':
      parts.push(bytes(p.total ?? p.transferred), t('transfers.row.seeding'))
      break
    case 'Completed':
      parts.push(bytes(p.total ?? p.transferred))
      break
  }
  return joinParts(...parts)
})

const bar = computed(() => {
  if (done.value || state.value === 'Queued') return null
  if (state.value === 'Failed') return 'failed' as const
  if (state.value === 'Paused') return 'paused' as const
  return 'moving' as const
})
const tone = computed(() => stateTone(state.value))
const barValue = computed(() => (share.value === null ? (isRunning(state.value) ? null : 0) : Math.floor(share.value)))

/** The one action the row shows: answering, pausing, resuming or retrying */
const action = computed(() => {
  if (props.asking) return { label: t('transfers.row.answer'), icon: 'i-lucide-message-circle-question', run: () => emit('answer') }
  if (canPause(state.value)) return { label: t('transfers.row.pause'), icon: 'i-lucide-pause', run: () => emit('pause') }
  if (state.value === 'Failed') return { label: t('transfers.row.retry'), icon: 'i-lucide-rotate-ccw', run: () => emit('resume') }
  if (canResume(state.value)) return { label: t('transfers.row.resume'), icon: 'i-lucide-play', run: () => emit('resume') }
  return null
})

const menu = computed<DropdownMenuItem[][]>(() => [
  [
    { label: t('transfers.row.details'), icon: dir.value === 'rtl' ? 'i-lucide-panel-left-open' : 'i-lucide-panel-right-open', onSelect: () => emit('open') },
    { label: t('transfers.row.copyLink'), icon: 'i-lucide-copy', onSelect: () => emit('copy') },
    ...(props.needsAccount ? [{ label: t('transfers.row.signIn'), icon: 'i-lucide-log-in', onSelect: () => emit('signIn') }] : []),
    ...(waiting.value ? [{ label: t('transfers.row.retryNow'), icon: 'i-lucide-rotate-ccw', onSelect: () => emit('resume') }] : []),
  ],
  [
    { label: t('transfers.row.remove'), icon: 'i-lucide-list-x', onSelect: () => emit('remove', false) },
    { label: t('transfers.row.removeAndDelete'), icon: 'i-lucide-trash-2', color: 'error', onSelect: () => emit('remove', true) },
  ],
])

const busy = ref(false)
async function run(task: () => void): Promise<void> {
  busy.value = true
  try {
    task()
  } finally {
    // The change shows when the job's event comes; the spinner only acknowledges the click
    setTimeout(() => (busy.value = false), 400)
  }
}

function onClick(event: MouseEvent): void {
  // A click on the row opens its details, except on its own controls
  if (!(event.target as HTMLElement).closest('button, a, input, [role="checkbox"], [role="menuitem"]')) {
    emit('open')
  }
}
</script>

<template>
  <li
    class="row part-list-row"
    :class="{ 'row--compact': compact, 'row--selected': selected, 'row--selecting': selecting, 'row--done': done, 'row--failed': state === 'Failed' }"
    :data-job="job.id"
    :data-state="job.state"
    :data-direction="direction(job)"
    @click="onClick"
  >
    <div class="row__margin">
      <span class="row__number part-list-number numeric tabular" aria-hidden="true">{{ String(number).padStart(3, '0') }}</span>
      <UCheckbox
        class="row__check"
        :model-value="selected"
        :aria-label="t('transfers.row.select', { name })"
        @update:model-value="(value) => emit('select', value === true)"
      />
    </div>
    <div class="row__main">
      <div class="row__title">
        <UTooltip :text="joinParts(name, job.reference)">
          <button type="button" class="row__name" @click="emit('open')">{{ middleTruncate(name) }}</button>
        </UTooltip>
        <UTooltip :text="way.label">
          <span class="row__way" role="img" :aria-label="way.label"><UIcon :name="way.icon" aria-hidden="true" /></span>
        </UTooltip>
        <StatusMarker :tone="tone" :label="statusText(job)" :turning="tone === 'accent'" size="sm" />
        <p v-if="compact" class="row__meta row__meta--inline tabular" :class="{ 'row__meta--error': state === 'Failed' }">
          {{ state === 'Failed' ? failure : meta }}
        </p>
      </div>
      <template v-if="!compact">
        <p class="row__meta tabular" :class="{ 'row__meta--error': state === 'Failed' }">
          <template v-if="state === 'Failed'">{{ failure }}</template>
          <template v-else>{{ meta }}<template v-if="facts"> · {{ facts }}</template></template>
          <template v-if="state === 'Completed' && completed">
            · {{ t('transfers.row.completed') }}
            <UTooltip :text="absoluteTime(completed)">
              <time :datetime="job.completed ?? undefined" tabindex="0">{{ relativeTime(completed, now) }}</time>
            </UTooltip>
            · <bdi class="numeric">{{ job.destination }}</bdi>
          </template>
        </p>
        <!-- One that failed for want of an account is a sign-in away from going on -->
        <AppButton v-if="needsAccount" kind="secondary" size="sm" icon="i-lucide-log-in" :ui="{ leadingIcon: 'rtl:-scale-x-100' }" class="row__sign-in" @click="emit('signIn')">{{ t('transfers.row.signIn') }}</AppButton>
        <ProgressLine v-if="bar" class="row__bar" :value="barValue" :state="bar" :label="name" />
      </template>
    </div>
    <span class="row__value tabular">
      <template v-if="share !== null && state !== 'Queued'"
        ><template v-for="(part, index) in percentParts(share)" :key="index"
          ><span v-if="part.sign" class="row__percent">{{ part.text }}</span><template v-else>{{ part.text }}</template></template
        ></template
      >
      <template v-else>—</template>
    </span>
    <div class="row__actions">
      <UTooltip v-if="action" :text="action.label">
        <AppButton kind="quiet" :icon="action.icon" :aria-label="action.label" :loading="busy" @click="run(action.run)" />
      </UTooltip>
      <UDropdownMenu :items="menu" :content="{ align: 'end' }">
        <AppButton kind="quiet" icon="i-lucide-ellipsis" :aria-label="t('transfers.row.more', { name })" />
      </UDropdownMenu>
    </div>
  </li>
</template>

<style scoped>
/* A line of the ledger: the margin with its number, what the line is about, how far, and what can be done */
.row {
  display: grid;
  grid-template-columns: var(--list-gutter-width) minmax(0, 1fr) auto auto;
  align-items: center;
  gap: var(--space-3);
  min-height: var(--row-height);
  padding-block: var(--space-3);
  padding-inline: 0 var(--space-3);
  border-bottom: var(--line-thin) solid var(--color-list-rule);
  cursor: pointer;
  transition: background-color var(--duration-fast) var(--ease-out);
}
.row:hover {
  background: color-mix(in srgb, var(--color-accent-soft) 45%, transparent);
}
.row--selected {
  background: var(--color-accent-soft);
}
.row--compact {
  min-height: var(--control-lg);
  padding-top: var(--space-1);
  padding-bottom: var(--space-1);
}
.row:last-child {
  border-bottom: 0;
}
/* The margin: the line's number, in ink as it runs, green once done and red once failed; its check box takes the
   number's place on hover or focus, and stays once something is selected */
.row__margin {
  position: relative;
  display: flex;
  align-items: center;
  justify-content: center;
  align-self: stretch;
}
.row__number {
  color: var(--color-text-subtle);
  font-size: var(--text-2xs);
  transition: opacity var(--duration-fast) var(--ease-out);
}
.row--done .row__number {
  color: var(--color-success);
}
.row--failed .row__number {
  color: var(--color-danger);
}
.row__check {
  position: absolute;
  opacity: 0;
  transition: opacity var(--duration-fast) var(--ease-out);
}
.row:hover .row__check,
.row:focus-within .row__check,
.row--selecting .row__check {
  opacity: 1;
}
.row:hover .row__number,
.row:focus-within .row__number,
.row--selecting .row__number {
  opacity: 0;
}
.row__main {
  display: flex;
  flex-direction: column;
  gap: var(--space-0-5);
  min-width: 0;
}
.row__title {
  display: flex;
  align-items: center;
  gap: var(--space-2);
  min-width: 0;
}
.row__name {
  overflow: hidden;
  padding: 0;
  border: 0;
  border-radius: var(--radius-sm);
  background: none;
  color: var(--color-text);
  font-size: var(--text-base);
  font-weight: var(--weight-medium);
  text-align: start;
  text-overflow: ellipsis;
  white-space: nowrap;
  cursor: pointer;
}
.row__name:hover {
  text-decoration: underline;
  text-decoration-color: var(--color-list-gutter);
  text-underline-offset: var(--underline-offset);
}
.row__way {
  display: inline-flex;
  flex: none;
  color: var(--color-text-subtle);
}
.row__meta {
  overflow: hidden;
  color: var(--color-text-muted);
  font-size: var(--text-xs);
  text-overflow: ellipsis;
  white-space: nowrap;
}
.row__meta--inline {
  min-width: 0;
}
.row__meta--error {
  color: var(--color-danger);
}
.row:not(.row--compact) .row__meta--error {
  white-space: normal;
}
.row__sign-in {
  align-self: flex-start;
  margin-block: var(--space-1);
}
.row__bar {
  margin-top: var(--space-1);
}
.row__value {
  width: var(--list-col-progress);
  color: var(--color-text);
  font-family: var(--font-heading);
  font-size: var(--text-xl);
  line-height: 1;
  text-align: end;
}
.row__percent {
  margin-inline-start: var(--space-px);
  color: var(--color-text-subtle);
  font-size: var(--text-xs);
}
.row--done .row__value,
.row[data-state='Queued'] .row__value {
  color: var(--color-text-muted);
  font-family: var(--font-body);
  font-size: var(--text-sm);
}
.row--compact .row__value {
  font-size: var(--text-base);
}
.row__actions {
  display: flex;
  justify-content: flex-end;
  width: var(--list-col-size);
  gap: var(--space-0-5);
}
@media (max-width: 639px) {
  .row {
    grid-template-columns: var(--list-gutter-width-sm) minmax(0, 1fr) auto;
  }
  /* The name has the first line to itself; which way and the seal go below it */
  .row:not(.row--compact) .row__title {
    flex-wrap: wrap;
    row-gap: var(--space-0-5);
  }
  .row:not(.row--compact) .row__name {
    flex: 1 1 100%;
  }
  .row__value {
    display: none;
  }
  .row__check {
    opacity: 1;
  }
  .row__number {
    opacity: 0;
  }
}
</style>
