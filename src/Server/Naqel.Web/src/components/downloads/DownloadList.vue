<script setup lang="ts">
import { useIntervalFn } from '@vueuse/core'
import { shallowRef } from 'vue'
import type { JobInfo } from '../../api/client'
import DownloadRow from './DownloadRow.vue'
import { useQuestions } from '../../stores/questions'

// The downloads as rows divided by lines, under their toolbar; skeleton rows until the first list arrives, and a footer
// that says where they save
defineProps<{ jobs: JobInfo[]; loaded: boolean; of: number; destination: string | null; selected: Set<string>; compact: boolean }>()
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
</script>

<template>
  <section class="download-list" aria-label="Downloads">
    <slot name="toolbar" />
    <div v-if="!loaded" aria-busy="true" aria-label="Loading downloads">
      <div v-for="row in 4" :key="row" class="skeleton-row">
        <USkeleton class="skeleton-row__tile" />
        <div class="skeleton-row__lines">
          <USkeleton class="h-3 w-2/5" />
          <USkeleton class="h-2.5 w-3/5" />
          <USkeleton class="h-1.5 w-full" />
        </div>
      </div>
    </div>
    <template v-else>
      <TransitionGroup name="row" tag="ul" class="download-list__rows" data-testid="jobs">
        <DownloadRow
          v-for="job in jobs"
          :key="job.id"
          :job="job"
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
    <footer v-if="loaded && jobs.length > 0" class="download-list__footer tabular">
      Showing {{ jobs.length }} of {{ of }}<template v-if="destination">
        · Downloads save to <span class="mono">{{ destination }}</span></template
      >
    </footer>
  </section>
</template>

<style scoped>
.download-list {
  border: 1px solid var(--color-border);
  border-radius: var(--radius-lg);
  background: var(--color-bg);
  overflow: hidden;
  transition: opacity var(--duration-base) var(--ease-out);
}
.skeleton-row {
  display: flex;
  align-items: center;
  gap: var(--space-4);
  height: var(--row-height);
  padding: 0 var(--space-4);
  border-bottom: 1px solid var(--color-border);
}
.skeleton-row__tile {
  width: 40px;
  height: 40px;
  flex: none;
  border-radius: var(--radius-md);
}
.skeleton-row__lines {
  display: flex;
  flex: 1;
  flex-direction: column;
  gap: var(--space-2);
}
.download-list__rows {
  margin: 0;
  padding: 0;
  list-style: none;
}
.download-list__footer {
  padding: var(--space-3) var(--space-4);
  border-top: 1px solid var(--color-border);
  color: var(--color-text-muted);
  font-size: var(--text-xs);
}
.row-enter-from,
.row-leave-to {
  opacity: 0;
  transform: translateY(-4px);
}
.row-enter-active,
.row-leave-active {
  transition:
    opacity var(--duration-base) var(--ease-out),
    transform var(--duration-base) var(--ease-out);
}
.row-move {
  transition: transform var(--duration-base) var(--ease-out);
}
</style>
