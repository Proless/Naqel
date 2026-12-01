<script setup lang="ts">
import { computed } from 'vue'
import { useRoute } from 'vue-router'
import DownloadList from '../components/downloads/DownloadList.vue'
import PageHeader from '../components/layout/PageHeader.vue'
import { bytes } from '../lib/format'
import { totalSize, type JobFilter } from '../lib/jobs'
import { useDownloads } from '../stores/downloads'
import { useServer } from '../stores/server'

const route = useRoute()
const downloads = useDownloads()
const server = useServer()

const filter = computed(() => route.params.filter as JobFilter)
const jobs = computed(() => downloads.filtered(filter.value))

const titles: Record<JobFilter, string> = { all: 'All downloads', active: 'Active', completed: 'Completed', failed: 'Failed' }
const empty = {
  all: { icon: 'i-lucide-inbox', title: 'No downloads yet', description: 'Downloads added from the desktop app or the API show here as they happen.' },
  active: { icon: 'i-lucide-activity', title: 'Nothing is downloading', description: 'Downloads that wait, run or are paused show here.' },
  completed: { icon: 'i-lucide-circle-check', title: 'Nothing has finished yet', description: 'Finished downloads show here.' },
  failed: { icon: 'i-lucide-circle-x', title: 'Nothing has failed', description: 'Downloads that fail show here, with why.' },
}
const subtitle = computed(() => {
  if (!downloads.loaded || jobs.value.length === 0) return undefined
  const count = jobs.value.length
  return `${count} ${count === 1 ? 'item' : 'items'} · ${bytes(totalSize(jobs.value))} total`
})
</script>

<template>
  <PageHeader :title="titles[filter]" :subtitle="subtitle" />
  <DownloadList :jobs="jobs" :loaded="downloads.loaded" :of="downloads.counts.all" :destination="server.defaultDestination">
    <UEmpty v-if="jobs.length === 0" v-bind="empty[filter]" variant="naked" size="lg" class="py-12" />
  </DownloadList>
</template>
