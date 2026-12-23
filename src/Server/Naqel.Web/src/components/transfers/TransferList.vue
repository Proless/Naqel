<script setup lang="ts">
import { useI18n } from 'vue-i18n'
import { useIntervalFn, useTimeoutFn } from '@vueuse/core'
import { shallowRef, watch } from 'vue'
import type { JobInfo } from '../../api/client'
import TransferRow from './TransferRow.vue'
import ListSheet from '../common/ListSheet.vue'
import { useSignIn } from '../../composables/useSignIn'
import { useQuestions } from '../../stores/questions'

// The transfers, on a ListSheet with a gutter for the lines' numbers, under their toolbar and above column heads;
// skeleton lines until the first list arrives, and a footer that says where they save
const props = defineProps<{ jobs: JobInfo[]; loaded: boolean; of: number; destination: string | null; selected: Set<string>; compact: boolean }>()
const emit = defineEmits<{
  select: [id: string, selected: boolean]
  open: [job: JobInfo]
  pause: [job: JobInfo]
  resume: [job: JobInfo]
  answer: [job: JobInfo]
  signIn: [job: JobInfo]
  copy: [job: JobInfo]
  remove: [job: JobInfo, deleteData: boolean]
}>()
const questions = useQuestions()
const { t } = useI18n()
const { serviceFor } = useSignIn()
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
  <ListSheet class="transfer-list" :label="t('transfers.list.label')" gutter>
    <slot name="toolbar" />
    <div v-if="!loaded" class="part-list__rows" aria-busy="true" :aria-label="t('transfers.list.loading')">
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
      <!-- The column heads, for the eye; each line says what its parts are -->
      <div v-if="jobs.length > 0 && !compact" class="transfer-list__heads caps" aria-hidden="true">
        <span class="transfer-list__head--number">{{ t('transfers.list.number') }}</span>
        <span>{{ t('transfers.list.transfer') }}</span>
        <span class="transfer-list__head--value">{{ t('transfers.list.done') }}</span>
        <span />
      </div>
      <TransitionGroup name="row" tag="ul" class="part-list__rows" data-testid="jobs">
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
          :needs-account="serviceFor(job) !== null"
          @select="(value) => emit('select', job.id, value)"
          @open="emit('open', job)"
          @pause="emit('pause', job)"
          @resume="emit('resume', job)"
          @answer="emit('answer', job)"
          @sign-in="emit('signIn', job)"
          @copy="emit('copy', job)"
          @remove="(deleteData) => emit('remove', job, deleteData)"
        />
      </TransitionGroup>
      <slot />
    </template>
    <footer v-if="loaded && jobs.length > 0" class="transfer-list__footer tabular">
      {{ t('transfers.list.shown', { shown: jobs.length, of }) }}<template v-if="destination">
        · {{ t('transfers.list.savesTo') }} <bdi class="numeric">{{ destination }}</bdi></template
      >
    </footer>
  </ListSheet>
</template>

<style scoped>
.skeleton-row {
  display: flex;
  align-items: center;
  gap: var(--space-4);
  height: var(--row-height);
  padding-inline-end: var(--space-4);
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
  padding-block: var(--space-2);
  padding-inline: 0 var(--space-3);
  border-bottom: var(--line-thin) solid var(--color-border);
  color: var(--color-text-subtle);
}
.transfer-list__head--number {
  text-align: center;
}
.transfer-list__head--value {
  text-align: end;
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
  transform: translateX(calc(-1 * var(--reveal-offset)));
}
/* A line comes in from the start of the line, which is the right in right to left */
[dir='rtl'] .row-enter-from,
[dir='rtl'] .row-leave-to {
  transform: translateX(var(--reveal-offset));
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
  .transfer-list__heads {
    display: none;
  }
}
</style>
