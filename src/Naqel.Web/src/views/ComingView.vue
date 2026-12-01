<script setup lang="ts">
import { NEmpty, NH2 } from 'naive-ui'

defineProps<{ title: string }>()
</script>

<template>
  <NH2>{{ title }}</NH2>
  <NEmpty :description="`${title} come to the web UI next; until then, the desktop app or the API manage them.`" class="empty" />
</template>

<style scoped>
.empty {
  margin-top: 64px;
}
</style>
