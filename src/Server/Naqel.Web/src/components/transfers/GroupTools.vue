<script setup lang="ts">
import { computed } from 'vue'
import { useI18n } from 'vue-i18n'
import type { TransferInfo } from '../../api/client'
import { useTransferActions } from '../../composables/useTransferActions'
import { bytes } from '../../lib/format'
import type { Group } from '../../lib/groups'
import { remainingSize } from '../../lib/transfers'
import RunningTools from './RunningTools.vue'

// What a group's heading strip has besides its name: about all of its transfers, and what can be done with them
const props = defineProps<{ group: Group; transfers: TransferInfo[]; queued: TransferInfo[] }>()
const actions = useTransferActions()
const { t } = useI18n()
const paused = computed(() => (props.group === 'queue' ? props.transfers.filter((transfer) => transfer.state === 'Paused') : []))
const remaining = computed(() => (props.group === 'queue' ? remainingSize(props.transfers) : 0))
</script>

<template>
  <RunningTools v-if="group === 'in-progress'" :transfers="transfers" :queued="queued" />
  <template v-else-if="group === 'queue'">
    <span v-if="remaining > 0" class="remaining">{{ t('transfers.group.remaining', { size: bytes(remaining) }) }}</span>
    <AppButton v-if="paused.length > 0" kind="secondary" icon="i-lucide-play" @click="actions.resume(paused)">{{ t('transfers.group.resumeAll') }}</AppButton>
  </template>
  <AppButton v-else-if="group === 'completed'" kind="secondary" @click="actions.askRemove(transfers)">{{ t('transfers.group.removeAll') }}</AppButton>
</template>

<style scoped>
.remaining {
  color: var(--color-text-muted);
  white-space: nowrap;
}
@container sheet (max-width: 639px) {
  .remaining {
    display: none;
  }
}
</style>
