<script setup lang="ts">
import { computed, ref, watch } from 'vue'
import { useI18n } from 'vue-i18n'
import type { JobInfo } from '../../api/client'
import { jobName } from '../../lib/format'

// Asks before removing transfers; deleting what they saved can't be undone, so it's a choice of its own
const open = defineModel<boolean>('open', { default: false })
const props = defineProps<{ jobs: readonly JobInfo[]; deleteData?: boolean }>()
const emit = defineEmits<{ remove: [deleteData: boolean] }>()
const { t } = useI18n()
// Starts as asked each time, such as from "Remove and delete files"
const deleteData = ref(false)
watch(open, (isOpen) => isOpen && (deleteData.value = props.deleteData ?? false))

const title = computed(() =>
  props.jobs.length === 1 ? t('transfers.remove.one', { name: jobName(props.jobs[0]!) }) : t('transfers.remove.many', { count: props.jobs.length }),
)
</script>

<template>
  <AppDialog v-model:open="open" :title="title" :description="t('transfers.remove.description')">
    <template #body>
      <UCheckbox v-model="deleteData" :label="t('transfers.remove.alsoDelete')" :description="t('transfers.remove.cantUndo')" />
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
