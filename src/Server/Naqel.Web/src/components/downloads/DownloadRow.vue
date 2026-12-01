<script setup lang="ts">
import { computed } from 'vue'
import type { JobInfo } from '../../api/client'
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

// One download: its file, its state in words and colour, what it's doing in a meta line, and how far it got
const props = defineProps<{ job: JobInfo; now: Date }>()

const name = computed(() => jobName(props.job))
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
    case 'Failed':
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
/** The bar's value: null shows it moving without a share, while the size isn't known */
const barValue = computed(() => (share.value === null ? (isRunning(state.value) ? null : 0) : Math.floor(share.value)))
const badgeColor = { neutral: 'neutral', accent: 'primary', success: 'success', warning: 'warning', danger: 'error' } as const
</script>

<template>
  <li class="row" :data-job="job.id" :data-state="job.state">
    <span class="row__tile" :class="{ 'row__tile--done': done, 'row__tile--failed': state === 'Failed' }" aria-hidden="true">
      {{ extensionOf(name) }}
    </span>
    <div class="row__main">
      <div class="row__title">
        <UTooltip :text="`${name} · ${job.reference}`">
          <span class="row__name" tabindex="0">{{ middleTruncate(name) }}</span>
        </UTooltip>
        <UBadge :color="badgeColor[stateTone(state)]" variant="soft" class="row__badge">
          <span class="row__dot" aria-hidden="true" />{{ stateText(state) }}
        </UBadge>
      </div>
      <p class="row__meta tabular" :class="{ 'row__meta--error': state === 'Failed' }">
        <template v-if="state === 'Failed'">{{ job.error?.message ?? 'It failed without saying why' }}</template>
        <template v-else>{{ meta }}</template>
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
    </div>
    <span class="row__value tabular">
      <template v-if="done">Done</template>
      <template v-else-if="share !== null && state !== 'Queued'">{{ Math.floor(share) }}%</template>
      <template v-else>—</template>
    </span>
  </li>
</template>

<style scoped>
.row {
  display: flex;
  align-items: center;
  gap: var(--space-4);
  min-height: var(--row-height);
  padding: var(--space-3) var(--space-4);
  border-bottom: 1px solid var(--color-border);
}
.row:last-child {
  border-bottom: 0;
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
  font-weight: var(--weight-medium);
  text-overflow: ellipsis;
  white-space: nowrap;
  border-radius: var(--radius-sm);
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
.row__meta--error {
  color: var(--color-danger);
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
@media (max-width: 639px) {
  .row {
    gap: var(--space-3);
    padding: var(--space-3);
  }
  .row__tile {
    display: none;
  }
}
</style>
