<script setup lang="ts">
import { useDesignPart } from '../../designs'
import DefaultWordmark from './DefaultWordmark.vue'

// Naqel's name and mark, as the design shown draws it
defineProps<{ compact?: boolean }>()
const wordmark = useDesignPart('wordmark', DefaultWordmark)
</script>

<template>
  <component :is="wordmark" :compact="compact" />
</template>
