<script setup lang="ts">
import PageHeader from '../components/layout/PageHeader.vue'

defineProps<{ title: string }>()
</script>

<template>
  <PageHeader :title="title" />
  <UEmpty
    icon="i-lucide-construction"
    :title="`${title} come to the web UI next`"
    description="Until then, the desktop app or the API manage them."
    size="lg"
  />
</template>
