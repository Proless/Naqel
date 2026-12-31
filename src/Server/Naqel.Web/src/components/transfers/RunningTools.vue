<script setup lang="ts">
import { computed } from 'vue'
import { useI18n } from 'vue-i18n'
import { useTransferActions } from '../../composables/useTransferActions'
import type { TransferInfo } from '../../api/client'
import { canPause } from '../../lib/actions'
import { amountParts, rate } from '../../lib/format'
import { useTransfers } from '../../stores/transfers'
import SpeedGraph from './SpeedGraph.vue'
import SpeedLimit from './SpeedLimit.vue'

// In the heading of the transfers in progress: how fast they go together, now and over the last minutes, the limit for it, and
// pausing them all, with those in the queue, as those would start in their place
const props = defineProps<{ transfers: TransferInfo[]; queued: TransferInfo[] }>()
const actions = useTransferActions()
const store = useTransfers()
const { t } = useI18n()
const speed = computed(() => amountParts(rate(store.activity.bytesPerSecond)))
const pausable = computed(() => props.transfers.some((transfer) => canPause(transfer.state)))
</script>

<template>
  <SpeedGraph />
  <p v-if="speed[0]" class="speed headline" data-testid="speed"><bdi>{{ speed[0] }}<span class="speed__unit">&nbsp;{{ speed[1] }}</span></bdi></p>
  <span class="limit"><SpeedLimit /></span>
  <AppButton v-if="pausable" kind="secondary" icon="i-lucide-pause" :aria-label="t('transfers.group.pauseAll')" @click="actions.pause([...transfers, ...queued])">
    <span class="pause__word">{{ t('transfers.group.pauseAll') }}</span>
  </AppButton>
</template>

<style scoped>
.speed {
  margin-inline: var(--space-1) var(--space-2);
  font-size: var(--text-xl);
  white-space: nowrap;
}
.speed__unit {
  color: var(--color-text-muted);
  font-size: var(--text-md);
  font-weight: var(--weight-medium);
}
@container sheet (max-width: 899px) {
  .pause__word {
    display: none;
  }
}
/* On a phone the limit is in the settings alone */
@container sheet (max-width: 639px) {
  .limit {
    display: none;
  }
}
</style>
