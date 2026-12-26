<script setup lang="ts">
import { computed } from 'vue'
import { spaceTaken, type LocationDetails } from '../../lib/locations'

// How much of a location is taken, as a bar, beside its words; nothing where its storage can't say
const props = defineProps<{ space?: LocationDetails }>()
const taken = computed(() => spaceTaken(props.space))
</script>

<template>
  <span v-if="taken !== null" class="taken" aria-hidden="true"><span :style="{ inlineSize: `${taken}%` }" /></span>
</template>

<style scoped>
.taken {
  display: flex;
  width: 100%;
  height: var(--progress-height-xs);
  overflow: hidden;
  border-radius: var(--progress-radius);
  background: var(--color-border);
}
.taken > span {
  background: var(--color-text-subtle);
}
</style>
