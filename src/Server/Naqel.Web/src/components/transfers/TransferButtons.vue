<script setup lang="ts">
import type { DropdownMenuItem } from '@nuxt/ui'
import { ref } from 'vue'
import { useI18n } from 'vue-i18n'
import type { MainAction } from '../../composables/useTransfer'
import RowMenu from '../common/RowMenu.vue'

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
</script>

<template>
  <div class="buttons" :class="{ 'buttons--main': main }">
    <AppButton v-if="main?.needed && !compact" kind="attention" :loading="busy" @click="run">{{ main.label }}</AppButton>
    <AppButton v-else-if="main" kind="secondary" square :icon="main.icon" :aria-label="main.label" :title="main.label" :loading="busy" @click="run" />
    <RowMenu :label="t('transfers.row.more', { name })" :items="menu" class="buttons__menu" />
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
