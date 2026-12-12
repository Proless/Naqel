<script setup lang="ts">
import type { DropdownMenuItem } from '@nuxt/ui'
import { computed, ref } from 'vue'
import type { JobInfo } from '../../api/client'
import { canPause, canResume } from '../../lib/actions'
import { direction, ways } from '../../lib/jobs'
import { factsLine } from '../../lib/facts'
import {
  absoluteTime,
  bytes,
  isDone,
  isRunning,
  jobName,
  middleTruncate,
  percent,
  rate,
  relativeTime,
  remaining,
  sourceOf,
  stateText,
  stateTone,
} from '../../lib/format'

// One transfer, as a line of the ledger (ADR-0025): its number in the margin (where its check box shows on hover), its
// file, which way it goes, its state as a seal in words and colour, what it's doing, how far it got as a ruled line
// drawn in copper, and what can be done with it
const props = defineProps<{ job: JobInfo; number: number; now: Date; selected: boolean; selecting: boolean; compact: boolean; asking: boolean }>()
const emit = defineEmits<{
  select: [selected: boolean]
  open: []
  pause: []
  resume: []
  answer: []
  copy: []
  remove: [deleteData: boolean]
}>()

const name = computed(() => jobName(props.job))
// What its engine says about it, such as a torrent's peers, after what it's doing (ADR-0024)
const facts = computed(() => factsLine(props.job.progress.facts))
const way = computed(() => ways[direction(props.job)])
const progress = computed(() => props.job.progress)
const state = computed(() => props.job.state)
const done = computed(() => isDone(state.value))
const share = computed(() => (done.value ? 100 : percent(progress.value.transferred, progress.value.total)))
const source = computed(() => sourceOf(props.job.reference))
const size = computed(() =>
  progress.value.total === null ? bytes(progress.value.transferred) : `${bytes(progress.value.transferred)} of ${bytes(progress.value.total)}`,
)
// Finished is never in the future, though the clock the list keeps moves on only every half minute
const completed = computed(() => (props.job.completed ? new Date(Math.min(Date.parse(props.job.completed), props.now.getTime())) : null))

/** What the job is doing, in a few words, by state */
const meta = computed(() => {
  const parts: string[] = []
  const p = progress.value
  switch (state.value) {
    case 'Queued':
      parts.push('Waiting in the queue')
      if (p.total !== null) parts.push(bytes(p.total))
      break
    case 'Preparing':
    case 'Checking':
      parts.push(source.value, `${stateText(state.value)}…`)
      break
    case 'Transferring':
      parts.push(source.value, size.value, rate(p.rate), remaining(p.transferred, p.total, p.rate) && `${remaining(p.transferred, p.total, p.rate)} left`)
      break
    case 'NeedsAttention':
      parts.push(source.value, 'Waiting for an answer to a question')
      break
    case 'Paused':
      parts.push(source.value, share.value === null ? `Paused at ${bytes(p.transferred)}` : `Paused at ${Math.floor(share.value)}%`)
      break
    case 'Finishing':
      parts.push(source.value, 'Finishing…')
      break
    case 'Seeding':
      parts.push(bytes(p.total ?? p.transferred), 'Seeding')
      break
    case 'Completed':
      parts.push(bytes(p.total ?? p.transferred))
      break
  }
  return parts.filter(Boolean).join(' · ')
})

const bar = computed(() => {
  if (done.value || state.value === 'Queued') return null
  if (state.value === 'Failed') return 'error' as const
  if (state.value === 'Paused') return 'neutral' as const
  return 'primary' as const
})
const barValue = computed(() => (share.value === null ? (isRunning(state.value) ? null : 0) : Math.floor(share.value)))

/** The one action the row shows: answering, pausing, resuming or retrying */
const action = computed(() => {
  if (props.asking) return { label: 'Answer the question', icon: 'i-lucide-message-circle-question', run: () => emit('answer') }
  if (canPause(state.value)) return { label: 'Pause', icon: 'i-lucide-pause', run: () => emit('pause') }
  if (state.value === 'Failed') return { label: 'Retry', icon: 'i-lucide-rotate-ccw', run: () => emit('resume') }
  if (canResume(state.value)) return { label: 'Resume', icon: 'i-lucide-play', run: () => emit('resume') }
  return null
})

const menu = computed<DropdownMenuItem[][]>(() => [
  [
    { label: 'Details', icon: 'i-lucide-panel-right-open', onSelect: () => emit('open') },
    { label: 'Copy link', icon: 'i-lucide-copy', onSelect: () => emit('copy') },
  ],
  [
    { label: 'Remove from list', icon: 'i-lucide-list-x', onSelect: () => emit('remove', false) },
    { label: 'Remove and delete files', icon: 'i-lucide-trash-2', color: 'error', onSelect: () => emit('remove', true) },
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
    class="row"
    :class="{ 'row--compact': compact, 'row--selected': selected, 'row--selecting': selecting, 'row--done': done, 'row--failed': state === 'Failed' }"
    :data-job="job.id"
    :data-state="job.state"
    :data-direction="direction(job)"
    @click="onClick"
  >
    <div class="row__margin">
      <span class="row__number numeric tabular" aria-hidden="true">{{ String(number).padStart(3, '0') }}</span>
      <UCheckbox
        class="row__check"
        :model-value="selected"
        :aria-label="`Select ${name}`"
        @update:model-value="(value) => emit('select', value === true)"
      />
    </div>
    <div class="row__main">
      <div class="row__title">
        <UTooltip :text="`${name} · ${job.reference}`">
          <button type="button" class="row__name" @click="emit('open')">{{ middleTruncate(name) }}</button>
        </UTooltip>
        <UTooltip :text="way.label">
          <span class="row__way" role="img" :aria-label="way.label"><UIcon :name="way.icon" aria-hidden="true" /></span>
        </UTooltip>
        <span class="state" :class="`state--${stateTone(state)}`"><span class="state__star" aria-hidden="true" />{{ stateText(state) }}</span>
        <p v-if="compact" class="row__meta row__meta--inline tabular" :class="{ 'row__meta--error': state === 'Failed' }">
          {{ state === 'Failed' ? (job.error?.message ?? 'It failed without saying why') : meta }}
        </p>
      </div>
      <template v-if="!compact">
        <p class="row__meta tabular" :class="{ 'row__meta--error': state === 'Failed' }">
          <template v-if="state === 'Failed'">{{ job.error?.message ?? 'It failed without saying why' }}</template>
          <template v-else>{{ meta }}<template v-if="facts"> · {{ facts }}</template></template>
          <template v-if="state === 'Completed' && completed">
            · finished
            <UTooltip :text="absoluteTime(completed)">
              <time :datetime="job.completed ?? undefined" tabindex="0">{{ relativeTime(completed, now) }}</time>
            </UTooltip>
            · <span class="numeric">{{ job.destination }}</span>
          </template>
        </p>
        <UProgress
          v-if="bar"
          v-model="barValue"
          class="row__bar"
          :class="`row__bar--${bar}`"
          :color="bar"
          size="xs"
          :aria-label="name"
          :ui="{ base: 'row__track', indicator: 'row__ink' }"
        />
      </template>
    </div>
    <span class="row__value tabular">
      <template v-if="done">Done</template>
      <template v-else-if="share !== null && state !== 'Queued'">{{ Math.floor(share) }}<span class="row__percent">%</span></template>
      <template v-else>—</template>
    </span>
    <div class="row__actions">
      <UTooltip v-if="action" :text="action.label">
        <UButton :icon="action.icon" color="neutral" variant="ghost" :aria-label="action.label" :loading="busy" @click="run(action.run)" />
      </UTooltip>
      <UDropdownMenu :items="menu" :content="{ align: 'end' }">
        <UButton icon="i-lucide-ellipsis" color="neutral" variant="ghost" :aria-label="`More for ${name}`" />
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
  padding: var(--space-3) var(--space-3) var(--space-3) 0;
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
  text-align: left;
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
/* The state as a seal: an eight-pointed star in its colour, and its word */
.state {
  display: inline-flex;
  flex: none;
  align-items: center;
  gap: var(--space-1);
  padding: var(--space-px) var(--space-2) var(--space-px) var(--space-1-5);
  border: var(--line-thin) solid currentColor;
  border-radius: var(--radius-sm);
  font-size: var(--text-2xs);
  font-weight: var(--weight-medium);
  letter-spacing: var(--tracking-label);
  line-height: 1.5;
}
.state__star {
  width: var(--mark-md);
  height: var(--mark-md);
  background: currentColor;
  clip-path: var(--marker-shape);
}
.state--neutral {
  color: var(--color-text-muted);
}
.state--accent {
  color: var(--color-accent-strong);
}
.state--accent .state__star {
  animation: turn var(--duration-turn) linear infinite;
}
.state--success {
  color: var(--color-success);
}
.state--warning {
  color: var(--color-warning);
}
.state--danger {
  color: var(--color-danger);
}
@keyframes turn {
  to {
    transform: rotate(360deg);
  }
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
/* How far, as a ruled line drawn in copper, its nib glowing while it moves */
.row__bar {
  margin-top: var(--space-1);
}
.row__bar :deep(.row__track) {
  height: var(--line-medium);
  border-radius: 0;
  background: var(--color-border);
  /* Clipped at its ends only, so the nib stands proud of the line */
  overflow: visible;
  clip-path: inset(-6px 0);
}
.row__bar :deep(.row__ink) {
  position: relative;
  border-radius: 0;
}
.row__bar--primary :deep(.row__ink)::after {
  content: '';
  position: absolute;
  top: 50%;
  right: calc(var(--mark-sm) / -2);
  width: var(--mark-sm);
  height: var(--mark-sm);
  border-radius: var(--radius-full);
  background: var(--color-accent);
  box-shadow: 0 0 0 var(--ring-width) color-mix(in srgb, var(--color-accent) 22%, transparent);
  transform: translateY(-50%);
  animation: nib var(--duration-glow) var(--ease-out) infinite;
}
.row__bar--neutral :deep(.row__ink) {
  background: var(--color-text-subtle);
}
@keyframes nib {
  50% {
    box-shadow: 0 0 0 var(--glow-width) color-mix(in srgb, var(--color-accent) 8%, transparent);
  }
}
.row__value {
  width: var(--list-col-progress);
  color: var(--color-text);
  font-family: var(--font-heading);
  font-size: var(--text-xl);
  line-height: 1;
  text-align: right;
}
.row__percent {
  margin-left: var(--space-px);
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
