<script setup lang="ts">
import type { DropdownMenuItem } from '@nuxt/ui'
import { ref } from 'vue'

// The menu at a row's end, with what else can be done with it, named for screen readers with the row (label). It's made as
// it's first opened, as a list has one in every row.
defineProps<{ label: string; items: DropdownMenuItem[] | DropdownMenuItem[][]; size?: 'sm' }>()
const opened = ref(false)
const open = ref(false)
function openMenu(): void {
  opened.value = true
  open.value = true
}
</script>

<template>
  <span class="row-menu">
    <UDropdownMenu v-if="opened" v-model:open="open" :items="items" :content="{ align: 'end' }">
      <AppButton type="button" kind="quiet" square :size="size" icon="i-lucide-ellipsis" :aria-label="label" />
    </UDropdownMenu>
    <AppButton v-else type="button" kind="quiet" square :size="size" icon="i-lucide-ellipsis" :aria-label="label" aria-haspopup="menu" @click="openMenu" />
  </span>
</template>

<style scoped>
.row-menu {
  display: inline-flex;
}
</style>
