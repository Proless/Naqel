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
  extensionOf,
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

// One transfer: its file, which way it goes, its state in words and colour, what it's doing, how far it got, and what
// can be done with it
const props = defineProps<{ job: JobInfo; now: Date; selected: boolean; selecting: boolean; compact: boolean; asking: boolean }>()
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
const badgeColor = { neutral: 'neutral', accent: 'primary', success: 'success', warning: 'warning', danger: 'error' } as const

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
    :class="{ 'row--compact': compact, 'row--selected': selected, 'row--selecting': selecting }"
    :data-job="job.id"
    :data-state="job.state"
    :data-direction="direction(job)"
    @click="onClick"
  >
    <UCheckbox
      class="row__check"
      :model-value="selected"
      :aria-label="`Select ${name}`"
      @update:model-value="(value) => emit('select', value === true)"
    />
    <span v-if="!compact" class="row__tile" :class="{ 'row__tile--done': done, 'row__tile--failed': state === 'Failed' }" aria-hidden="true">
      {{ extensionOf(name) }}
    </span>
    <div class="row__main">
      <div class="row__title">
        <UTooltip :text="`${name} · ${job.reference}`">
          <button type="button" class="row__name" @click="emit('open')">{{ middleTruncate(name) }}</button>
        </UTooltip>
        <UTooltip :text="way.label">
          <span class="row__way" role="img" :aria-label="way.label"><UIcon :name="way.icon" aria-hidden="true" /></span>
        </UTooltip>
        <UBadge :color="badgeColor[stateTone(state)]" variant="soft" class="row__badge">
          <span class="row__dot" aria-hidden="true" />{{ stateText(state) }}
        </UBadge>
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
            · <span class="mono">{{ job.destination }}</span>
          </template>
        </p>
        <UProgress
          v-if="bar"
          v-model="barValue"
          class="row__bar"
          :color="bar"
          size="sm"
          :aria-label="name"
          :ui="bar === 'neutral' ? { indicator: 'bg-(--color-text-subtle)' } : undefined"
        />
      </template>
    </div>
    <span class="row__value tabular">
      <template v-if="done">Done</template>
      <template v-else-if="share !== null && state !== 'Queued'">{{ Math.floor(share) }}%</template>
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
.row__way {
  display: inline-flex;
  flex: none;
  color: var(--color-text-muted);
}
.row {
  display: flex;
  align-items: center;
  gap: var(--space-3);
  min-height: var(--row-height);
  padding: var(--space-3) var(--space-3) var(--space-3) var(--space-4);
  border-bottom: 1px solid var(--color-border);
  cursor: pointer;
  transition: background-color var(--duration-fast) var(--ease-out);
}
.row:hover {
  background: var(--color-bg-subtle);
}
.row--selected {
  background: var(--color-accent-soft);
}
.row--compact {
  min-height: 48px;
  padding-top: var(--space-1);
  padding-bottom: var(--space-1);
}
.row:last-child {
  border-bottom: 0;
}
/* The checkbox shows on hover or focus, and always once something is selected */
.row__check {
  opacity: 0;
  transition: opacity var(--duration-fast) var(--ease-out);
}
.row:hover .row__check,
.row:focus-within .row__check,
.row--selecting .row__check {
  opacity: 1;
}
.row__tile {
  display: inline-flex;
  align-items: center;
  justify-content: center;
  width: 40px;
  height: 40px;
  flex: none;
  border-radius: var(--radius-md);
  background: var(--color-bg-muted);
  color: var(--color-text-muted);
  font-size: 10px;
  font-weight: var(--weight-semibold);
  letter-spacing: 0.02em;
}
.row__tile--done {
  background: var(--color-success-soft);
  color: var(--color-success);
}
.row__tile--failed {
  background: var(--color-danger-soft);
  color: var(--color-danger);
}
.row__main {
  display: flex;
  flex: 1;
  flex-direction: column;
  gap: 2px;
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
  font-weight: var(--weight-medium);
  text-align: left;
  text-overflow: ellipsis;
  white-space: nowrap;
  cursor: pointer;
}
.row__badge {
  flex: none;
  border-radius: var(--radius-full);
}
.row__dot {
  width: 6px;
  height: 6px;
  margin-right: 6px;
  border-radius: var(--radius-full);
  background: currentColor;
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
.row__bar {
  margin-top: var(--space-1);
}
.row__value {
  width: 48px;
  flex: none;
  color: var(--color-text-muted);
  font-weight: var(--weight-medium);
  text-align: right;
}
.row__actions {
  display: flex;
  flex: none;
  gap: 2px;
}
@media (max-width: 639px) {
  .row__tile,
  .row__value {
    display: none;
  }
  .row__check {
    opacity: 1;
  }
}
</style>
