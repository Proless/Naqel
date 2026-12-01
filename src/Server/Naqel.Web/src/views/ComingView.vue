<script setup lang="ts">
import { Construction } from 'lucide-vue-next'
import PageHeader from '../components/layout/PageHeader.vue'
import EmptyState from '../components/ui/EmptyState.vue'

defineProps<{ title: string }>()
</script>

<template>
  <PageHeader :title="title" />
  <div class="card">
    <EmptyState :icon="Construction" :title="`${title} come to the web UI next`" text="Until then, the desktop app or the API manage them." />
  </div>
</template>

<style scoped>
.card {
  border: 1px solid var(--color-border);
  border-radius: var(--radius-lg);
  background: var(--color-bg);
}
</style>
