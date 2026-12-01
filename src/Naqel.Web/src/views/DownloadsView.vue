<script setup lang="ts">
import { computed } from 'vue'
import { useRoute } from 'vue-router'
import { NEmpty, NFlex, NH2 } from 'naive-ui'
import JobCard from '../components/JobCard.vue'
import { useNaqel } from '../state/naqel'
import type { JobFilter } from '../state/jobs'

const naqel = useNaqel()
const route = useRoute()

const titles: Record<JobFilter, string> = { all: 'All downloads', active: 'Active', completed: 'Completed', failed: 'Failed' }
const filter = computed(() => route.params.filter as JobFilter)
const jobs = computed(() => naqel.jobs.filtered(filter.value))
</script>

<template>
  <NH2>{{ titles[filter] }}</NH2>
  <NFlex vertical :size="12" v-if="jobs.length > 0" data-testid="jobs">
    <JobCard v-for="job in jobs" :key="job.id" :job="job" />
  </NFlex>
  <NEmpty v-else :description="filter === 'all' ? 'No downloads yet' : 'None here'" class="empty" />
</template>

<style scoped>
.empty {
  margin-top: 64px;
}
</style>
