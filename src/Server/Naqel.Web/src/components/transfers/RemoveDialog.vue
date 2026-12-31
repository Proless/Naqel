<script setup lang="ts">
import { computed, ref, watch } from 'vue'
import { useI18n } from 'vue-i18n'
import type { TransferInfo } from '../../api/client'
import { transferName } from '../../lib/format'

// Asks before removing transfers; deleting what they saved can't be undone, so it's a choice of its own, and none for moves, as what
// they moved is nowhere else
const open = defineModel<boolean>('open', { default: false })
const props = defineProps<{ transfers: readonly TransferInfo[]; deleteData?: boolean }>()
const emit = defineEmits<{ remove: [deleteData: boolean] }>()
const { t } = useI18n()
// Starts as asked each time, such as from "Remove and delete files"
const deleteData = ref(false)
const moves = computed(() => props.transfers.some((transfer) => transfer.move))
const deletable = computed(() => props.transfers.some((transfer) => !transfer.move))
watch(open, (isOpen) => isOpen && (deleteData.value = (props.deleteData ?? false) && deletable.value))

const title = computed(() =>
  props.transfers.length === 1 ? t('transfers.remove.one', { name: transferName(props.transfers[0]!) }) : t('transfers.remove.many', { count: props.transfers.length }),
)
</script>

<template>
  <AppDialog v-model:open="open" :title="title" :description="deletable ? t('transfers.remove.description') : t('transfers.remove.movedKept')">
    <template v-if="deletable" #body>
      <UCheckbox v-model="deleteData" :label="t('transfers.remove.alsoDelete')" :description="moves ? `${t('transfers.remove.cantUndo')} ${t('transfers.remove.movedKept')}` : t('transfers.remove.cantUndo')" />
    </template>
    <template #footer>
      <div class="actions">
        <AppButton kind="secondary" @click="open = false">{{ t('common.cancel') }}</AppButton>
        <AppButton :kind="deleteData ? 'danger' : 'primary'" @click="emit('remove', deleteData)">
          {{ deleteData ? t('transfers.remove.removeAndDelete') : t('transfers.remove.remove') }}
        </AppButton>
      </div>
    </template>
  </AppDialog>
</template>

<style scoped>
.actions {
  display: flex;
  flex-wrap: wrap;
  justify-content: flex-end;
  gap: var(--space-2);
  width: 100%;
}
</style>
