<script setup lang="ts">
import { ArrowDownToLine } from 'lucide-vue-next'
</script>

<template>
  <span class="logo" aria-hidden="true"><ArrowDownToLine /></span>
</template>

<style scoped>
.logo {
  display: inline-flex;
  align-items: center;
  justify-content: center;
  width: 32px;
  height: 32px;
  flex: none;
  border-radius: var(--radius-md);
  background: var(--color-accent);
  color: var(--color-accent-text);
}
.logo svg {
  width: 18px;
  height: 18px;
  stroke-width: 2.25;
}
</style>
