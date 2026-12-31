<script setup lang="ts">
import { useMediaQuery } from '@vueuse/core'
import { computed, nextTick, ref, useTemplateRef, watch } from 'vue'
import { useI18n } from 'vue-i18n'
import { useLanguage } from '../../composables/useLanguage'
import { useOpenDialog } from '../../composables/useOpenDialogs'
import { useTransferActions } from '../../composables/useTransferActions'
import { transferName } from '../../lib/format'
import TransferPanel from './TransferPanel.vue'

// The details of the transfer that's shown: beside the list where there's room (1280px), so the list stays in use, and
// over it below that
const actions = useTransferActions()
const { t } = useI18n()
const { dir } = useLanguage()
const beside = useMediaQuery('(min-width: 1280px)')
const transfer = computed(() => actions.shown.value)
const name = computed(() => (transfer.value ? transferName(transfer.value) : ''))
const over = computed({
  get: () => transfer.value !== null && !beside.value,
  set: (open) => {
    if (!open) actions.close()
  },
})
const opened = useOpenDialog(() => over.value)
// While it slides out, what it showed is still there
const last = ref(transfer.value)
watch(transfer, (now) => {
  if (now) last.value = now
})

// The focus goes to it as it opens, and back to where it was as it closes; the panel over the list does so by itself
const aside = useTemplateRef<HTMLElement>('aside')
let before: HTMLElement | null = null
watch(
  () => (beside.value ? transfer.value?.id : undefined),
  async (id, was) => {
    if (id) {
      if (!was) before = document.activeElement instanceof HTMLElement ? document.activeElement : null
      await nextTick()
      aside.value?.focus({ preventScroll: true })
    } else if (was) {
      before?.focus({ preventScroll: true })
      before = null
    }
  },
)
</script>

<template>
  <Teleport v-if="transfer && beside" defer to="#beside">
    <aside ref="aside" class="beside" tabindex="-1" :aria-label="name" data-testid="details" @keydown.esc="actions.close">
      <TransferPanel :transfer="transfer" />
    </aside>
  </Teleport>
  <USlideover :key="opened" v-model:open="over" :title="name" :description="t('transfers.row.details')" :side="dir === 'rtl' ? 'left' : 'right'" :ui="{ content: 'sm:max-w-xl' }">
    <template #content>
      <div v-if="last" class="over" data-testid="details"><TransferPanel :transfer="transfer ?? last" /></div>
    </template>
  </USlideover>
</template>

<style scoped>
.beside {
  position: sticky;
  top: 0;
  width: var(--details-width);
  height: 100dvh;
  overflow-y: auto;
  border-inline-start: var(--line-thin) solid var(--color-border);
  outline: none;
  background: var(--color-surface-raised);
  box-shadow: var(--shadow-md);
  animation: beside-in var(--duration-slow) var(--ease-reveal);
}
@keyframes beside-in {
  from {
    opacity: 0;
  }
}
.over {
  height: 100%;
  overflow-y: auto;
}
</style>
