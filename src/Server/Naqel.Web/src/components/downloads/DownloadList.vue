<script setup lang="ts">
import { useIntervalFn } from '@vueuse/core'
import { shallowRef } from 'vue'
import type { JobInfo } from '../../api/client'
import DownloadRow from './DownloadRow.vue'
import SkeletonRows from '../ui/SkeletonRows.vue'

// The downloads as rows divided by lines; skeleton rows until the first list arrives, and a footer that says where
// they save
defineProps<{ jobs: JobInfo[]; loaded: boolean; of: number; destination: string | null }>()
// "3 minutes ago" moves on by itself
const now = shallowRef(new Date())
useIntervalFn(() => (now.value = new Date()), 30_000)
</script>

<template>
  <section class="download-list" aria-label="Downloads">
    <SkeletonRows v-if="!loaded" />
    <template v-else>
      <TransitionGroup name="row" tag="ul" class="download-list__rows" data-testid="jobs">
        <DownloadRow v-for="job in jobs" :key="job.id" :job="job" :now="now" />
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
