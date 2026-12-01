<script setup lang="ts">
import { computed } from 'vue'
import { NCard, NFlex, NProgress, NTag, NText } from 'naive-ui'
import type { JobInfo } from '../api/client'
import { bytes, fraction, isRunning, jobName, rate, remaining, stateText, stateType } from '../format'

const props = defineProps<{ job: JobInfo }>()

const progress = computed(() => props.job.progress)
const done = computed(() => props.job.state === 'Completed' || props.job.state === 'Seeding')
const percentage = computed(() => (done.value ? 100 : Math.round(fraction(progress.value.transferred, progress.value.total) * 1000) / 10))
const size = computed(() =>
  progress.value.total === null
    ? bytes(progress.value.transferred)
    : `${bytes(progress.value.transferred)} of ${bytes(progress.value.total)}`,
)
const transferring = computed(() => props.job.state === 'Transferring')
</script>

<template>
  <NCard size="small" :data-job="job.id">
    <NFlex justify="space-between" align="center" :wrap="false">
      <strong class="name" :title="job.reference">{{ jobName(job) }}</strong>
      <NTag :type="stateType(job.state)" size="small" round>{{ stateText(job.state) }}</NTag>
    </NFlex>
    <NProgress
      type="line"
      :percentage="percentage"
      :show-indicator="false"
      :processing="isRunning(job.state)"
      :status="job.state === 'Failed' ? 'error' : done ? 'success' : 'default'"
      class="bar"
    />
    <NFlex justify="space-between" :size="16">
      <NText depth="3">{{ size }}<template v-if="progress.total !== null"> · {{ percentage }}%</template></NText>
      <NText depth="3" v-if="transferring">
        {{ rate(progress.rate) }}<template v-if="remaining(progress.transferred, progress.total, progress.rate)">
          · {{ remaining(progress.transferred, progress.total, progress.rate) }} left</template
        >
      </NText>
    </NFlex>
    <NText v-if="job.error" type="error" class="error">{{ job.error.message }}</NText>
  </NCard>
</template>

<style scoped>
.name {
  overflow: hidden;
  text-overflow: ellipsis;
  white-space: nowrap;
}
.bar {
  margin: 8px 0 4px;
}
.error {
  display: block;
  margin-top: 4px;
}
</style>
