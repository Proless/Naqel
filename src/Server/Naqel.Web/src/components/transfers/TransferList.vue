<script setup lang="ts">
import { useIntervalFn, useTimeoutFn } from '@vueuse/core'
import { shallowRef, watch } from 'vue'
import type { JobInfo } from '../../api/client'
import TransferRow from './TransferRow.vue'
import { useQuestions } from '../../stores/questions'

// The transfers as a ledger (ADR-0025): numbered lines against a copper margin, under their toolbar; skeleton lines until
// the first list arrives, and a footer that says where they save
const props = defineProps<{ jobs: JobInfo[]; loaded: boolean; of: number; destination: string | null; selected: Set<string>; compact: boolean }>()
const emit = defineEmits<{
  select: [id: string, selected: boolean]
  open: [job: JobInfo]
  pause: [job: JobInfo]
  resume: [job: JobInfo]
  answer: [job: JobInfo]
  copy: [job: JobInfo]
  remove: [job: JobInfo, deleteData: boolean]
}>()
const questions = useQuestions()
// "3 minutes ago" moves on by itself
const now = shallowRef(new Date())
useIntervalFn(() => (now.value = new Date()), 30_000)
// As the list first shows, its lines ink in one after another; lines that come later arrive on their own
const firstShowing = shallowRef(false)
const { start: endFirstShowing } = useTimeoutFn(() => (firstShowing.value = false), 1200, { immediate: false })
watch(
  () => props.loaded,
  (loaded) => {
    if (!loaded) return
    firstShowing.value = true
    endFirstShowing()
  },
  { immediate: true },
)
</script>

<template>
  <section class="transfer-list" aria-label="Transfers">
    <slot name="toolbar" />
    <div v-if="!loaded" aria-busy="true" aria-label="Loading transfers">
      <div v-for="row in 4" :key="row" class="skeleton-row">
        <span class="skeleton-row__margin" />
        <div class="skeleton-row__lines">
          <USkeleton class="h-3 w-2/5" />
          <USkeleton class="h-2.5 w-3/5" />
          <USkeleton class="h-1.5 w-full" />
        </div>
      </div>
    </div>
    <template v-else>
      <!-- The ledger's column heads, for the eye; each line says what its parts are -->
      <div v-if="jobs.length > 0 && !compact" class="transfer-list__heads caps" aria-hidden="true">
        <span class="transfer-list__head--number">No.</span>
        <span>Transfer</span>
        <span class="transfer-list__head--value">Done</span>
        <span />
      </div>
      <TransitionGroup name="row" tag="ul" class="transfer-list__rows" data-testid="jobs">
        <TransferRow
          v-for="(job, index) in jobs"
          :key="job.id"
          :job="job"
          :number="index + 1"
          :class="{ reveal: firstShowing }"
          :style="{ '--i': Math.min(index, 12) }"
          :now="now"
          :selected="selected.has(job.id)"
          :selecting="selected.size > 0"
          :compact="compact"
          :asking="questions.forJob(job.id) !== null"
          @select="(value) => emit('select', job.id, value)"
          @open="emit('open', job)"
          @pause="emit('pause', job)"
          @resume="emit('resume', job)"
          @answer="emit('answer', job)"
          @copy="emit('copy', job)"
          @remove="(deleteData) => emit('remove', job, deleteData)"
        />
      </TransitionGroup>
      <slot />
    </template>
    <footer v-if="loaded && jobs.length > 0" class="transfer-list__footer tabular">
      Showing {{ jobs.length }} of {{ of }}<template v-if="destination">
        · Downloads save to <span class="numeric">{{ destination }}</span></template
      >
    </footer>
  </section>
</template>

<style scoped>
/* A sheet of the ledger on the parchment */
.transfer-list {
  border: var(--line-thin) solid var(--color-border);
  border-radius: var(--radius-lg);
  background: var(--color-surface-raised);
  box-shadow: var(--shadow-md);
  overflow: hidden;
  transition: opacity var(--duration-base) var(--ease-out);
}
/* The margin: two copper lines, as on ledger paper, beside the lines' numbers */
.transfer-list__rows,
.transfer-list > [aria-busy] {
  background-image: linear-gradient(
    to right,
    transparent calc(var(--list-gutter-width) - var(--space-1)),
    var(--color-list-gutter) calc(var(--list-gutter-width) - var(--space-1)),
    var(--color-list-gutter) calc(var(--list-gutter-width) - var(--line-thick)),
    transparent calc(var(--list-gutter-width) - var(--line-thick)),
    transparent calc(var(--list-gutter-width) - var(--line-thin)),
    var(--color-list-gutter) calc(var(--list-gutter-width) - var(--line-thin)),
    var(--color-list-gutter) var(--list-gutter-width),
    transparent var(--list-gutter-width)
  );
}
.skeleton-row {
  display: flex;
  align-items: center;
  gap: var(--space-4);
  height: var(--row-height);
  padding-right: var(--space-4);
  border-bottom: var(--line-thin) solid var(--color-list-rule);
}
.skeleton-row__margin {
  width: var(--list-gutter-width);
  flex: none;
}
.skeleton-row__lines {
  display: flex;
  flex: 1;
  flex-direction: column;
  gap: var(--space-2);
}
.transfer-list__heads {
  display: grid;
  grid-template-columns: var(--list-gutter-width) minmax(0, 1fr) var(--list-col-progress) var(--list-col-size);
  gap: var(--space-3);
  padding: var(--space-2) var(--space-3) var(--space-2) 0;
  border-bottom: var(--line-thin) solid var(--color-border);
  color: var(--color-text-subtle);
}
.transfer-list__head--number {
  text-align: center;
}
.transfer-list__head--value {
  text-align: right;
}
.transfer-list__rows {
  margin: 0;
  padding: 0;
  list-style: none;
}
.transfer-list__footer {
  padding: var(--space-3) var(--space-4);
  border-top: var(--line-thin) solid var(--color-border);
  background: var(--color-surface-page);
  color: var(--color-text-muted);
  font-size: var(--text-xs);
}
.row-enter-from,
.row-leave-to {
  opacity: 0;
  transform: translateX(-6px);
}
.row-enter-active,
.row-leave-active {
  transition:
    opacity var(--duration-slow) var(--ease-reveal),
    transform var(--duration-slow) var(--ease-reveal);
}
.row-move {
  transition: transform var(--duration-base) var(--ease-out);
}
@media (max-width: 639px) {
  .transfer-list {
    --list-gutter-width: var(--list-gutter-width-sm);
  }
  .transfer-list__heads {
    display: none;
  }
}
</style>
