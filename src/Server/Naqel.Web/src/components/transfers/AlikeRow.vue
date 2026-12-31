<script setup lang="ts">
import { computed, ref, useId } from 'vue'
import { useI18n } from 'vue-i18n'
import type { TransferInfo } from '../../api/client'
import { useTransferActions } from '../../composables/useTransferActions'
import { translatePluginMessage } from '../../i18n/plugins'
import { joinParts } from '../../i18n'
import { siteOf } from '../../lib/transfers'
import { useEngines } from '../../stores/engines'
import { useResolvers } from '../../stores/resolvers'
import AttentionRow from './AttentionRow.vue'

// Several transfers that failed at the same site for the same reason, as one row: tried again together, and each below
// once asked for
const props = defineProps<{ transfers: TransferInfo[] }>()
const actions = useTransferActions()
const engines = useEngines()
const resolvers = useResolvers()
const { t } = useI18n()
const open = ref(false)
const list = useId()

const reason = computed(() => {
  const first = props.transfers[0]!
  const site = siteOf(first) || resolvers.titleOf(first.resolver)
  if (!first.error) return joinParts(site, t('transfers.row.failedWithoutWhy'))
  // Where their words differ, such as by the file's name, the kind of failure says what they have in common
  const alike = props.transfers.every((transfer) => transfer.error?.message === first.error!.message)
  return joinParts(site, alike ? translatePluginMessage(engines.pluginOf(first.engine), first.error.key, first.error.message, first.error.arguments) : t(`errorKinds.${first.error.kind}`))
})
const needsAccount = computed(() => actions.serviceFor(props.transfers[0]!) !== null)
</script>

<template>
  <li class="alike" data-testid="alike">
    <div class="alike__head">
      <UIcon name="i-lucide-circle-alert" class="alike__icon" aria-hidden="true" />
      <div class="alike__body">
        <div class="alike__text">
          <span class="alike__title">{{ t('transfers.alike.failed', { count: transfers.length }) }}</span>
          <span class="alike__reason">{{ reason }}</span>
        </div>
        <div class="alike__buttons">
          <AppButton v-if="needsAccount" kind="attention" @click="actions.signIn(transfers)">{{ t('transfers.alike.signInAll') }}</AppButton>
          <AppButton v-else kind="attention" @click="actions.resume(transfers)">{{ t('transfers.alike.retryAll') }}</AppButton>
          <AppButton
            kind="secondary"
            square
            :icon="open ? 'i-lucide-chevron-up' : 'i-lucide-chevron-down'"
            :aria-label="open ? t('transfers.alike.hide') : t('transfers.alike.show')"
            :aria-expanded="open"
            :aria-controls="open ? list : undefined"
            @click="open = !open"
          />
        </div>
      </div>
    </div>
    <ul v-if="open" :id="list" class="alike__list">
      <AttentionRow v-for="transfer in transfers" :key="transfer.id" :transfer="transfer" />
    </ul>
  </li>
</template>

<style scoped>
.alike {
  position: relative;
}
.alike:not(:first-child)::before {
  position: absolute;
  inset-block-start: 0;
  inset-inline: var(--space-4);
  border-top: var(--line-thin) solid var(--color-divider);
  content: '';
}
.alike__head {
  display: flex;
  align-items: flex-start;
  gap: var(--space-3);
  padding: var(--space-3) var(--space-4);
}
.alike__icon {
  flex: none;
  margin-top: var(--space-2);
  color: var(--color-danger);
  font-size: var(--text-xl);
}
.alike__body {
  display: flex;
  flex: 1;
  flex-wrap: wrap;
  align-items: center;
  gap: var(--space-2) var(--space-4);
  min-width: 0;
}
.alike__text {
  display: flex;
  flex: 1 1 var(--card-min-width);
  flex-direction: column;
  min-width: 0;
}
.alike__title {
  font-size: var(--text-base);
  font-weight: var(--weight-semibold);
}
.alike__reason {
  color: var(--color-text-muted);
  font-size: var(--text-sm);
  overflow-wrap: anywhere;
}
.alike__buttons {
  display: flex;
  flex: none;
  gap: var(--space-1);
}
.alike__list {
  border-top: var(--line-thin) solid var(--color-divider);
  background: var(--color-surface-strip);
}
</style>
