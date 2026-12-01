<script setup lang="ts">
import { Activity, CircleCheck, CircleX, Inbox } from 'lucide-vue-next'
import { computed } from 'vue'
import { useRoute } from 'vue-router'
import DownloadList from '../components/downloads/DownloadList.vue'
import PageHeader from '../components/layout/PageHeader.vue'
import EmptyState from '../components/ui/EmptyState.vue'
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
  all: { icon: Inbox, title: 'No downloads yet', text: 'Downloads added from the desktop app or the API show here as they happen.' },
  active: { icon: Activity, title: 'Nothing is downloading', text: 'Downloads that wait, run or are paused show here.' },
  completed: { icon: CircleCheck, title: 'Nothing has finished yet', text: 'Finished downloads show here.' },
  failed: { icon: CircleX, title: 'Nothing has failed', text: 'Downloads that fail show here, with why.' },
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
    <EmptyState v-if="jobs.length === 0" v-bind="empty[filter]" />
  </DownloadList>
</template>
