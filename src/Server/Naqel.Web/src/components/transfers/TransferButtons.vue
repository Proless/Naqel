<script setup lang="ts">
import type { DropdownMenuItem } from '@nuxt/ui'
import { ref } from 'vue'
import { useI18n } from 'vue-i18n'
import type { MainAction } from '../../composables/useTransfer'

// What can be done with a transfer, at its row's end: the one thing first, in words where it needs the user, but in a table
// (compact), and the rest in a menu, which a phone leaves to the details where there's a first thing
const props = defineProps<{ name: string; main: MainAction | null; menu: DropdownMenuItem[][]; compact?: boolean }>()
const { t } = useI18n()

// The change shows when the transfer's event comes; this only acknowledges the click
const busy = ref(false)
function run(): void {
  busy.value = true
  props.main?.run()
  setTimeout(() => (busy.value = false), 400)
}

// The menu is made as it's first opened, as a list has one in every row
const opened = ref(false)
const open = ref(false)
function openMenu(): void {
  opened.value = true
  open.value = true
}
</script>

<template>
  <div class="buttons" :class="{ 'buttons--main': main }">
    <AppButton v-if="main?.needed && !compact" kind="attention" :loading="busy" @click="run">{{ main.label }}</AppButton>
    <AppButton v-else-if="main" kind="secondary" square :icon="main.icon" :aria-label="main.label" :title="main.label" :loading="busy" @click="run" />
    <UDropdownMenu v-if="opened" v-model:open="open" :items="menu" :content="{ align: 'end' }">
      <AppButton kind="quiet" square icon="i-lucide-ellipsis" :aria-label="t('transfers.row.more', { name })" class="buttons__menu" />
    </UDropdownMenu>
    <AppButton v-else kind="quiet" square icon="i-lucide-ellipsis" :aria-label="t('transfers.row.more', { name })" aria-haspopup="menu" class="buttons__menu" @click="openMenu" />
  </div>
</template>

<style scoped>
.buttons {
  display: flex;
  flex: none;
  align-items: center;
  justify-content: flex-end;
  gap: var(--space-1);
}
@container sheet (max-width: 639px) {
  .buttons--main .buttons__menu {
    display: none;
  }
}
</style>
