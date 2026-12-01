<script setup lang="ts">
import { computed, ref, watch } from 'vue'
import type { JobInfo } from '../../api/client'
import { jobName } from '../../lib/format'

// Asks before removing downloads; deleting what they downloaded can't be undone, so it's a choice of its own
const open = defineModel<boolean>('open', { default: false })
const props = defineProps<{ jobs: JobInfo[]; deleteData?: boolean }>()
const emit = defineEmits<{ remove: [deleteData: boolean] }>()
// Starts as asked, such as from "Remove and delete files"
const deleteData = ref(props.deleteData ?? false)
watch(open, (isOpen) => isOpen && (deleteData.value = props.deleteData ?? false))

const title = computed(() =>
  props.jobs.length === 1 ? `Remove ${jobName(props.jobs[0]!)}?` : `Remove ${props.jobs.length} downloads?`,
)
</script>

<template>
  <UModal v-model:open="open" :title="title" description="They're removed from the list. What they downloaded stays, unless you choose otherwise.">
    <template #body>
      <UCheckbox v-model="deleteData" label="Also delete what they downloaded" description="This can't be undone." />
    </template>
    <template #footer>
      <div class="actions">
        <UButton color="neutral" variant="outline" @click="open = false">Cancel</UButton>
        <UButton :color="deleteData ? 'error' : 'primary'" @click="emit('remove', deleteData)">
          {{ deleteData ? 'Remove and delete' : 'Remove' }}
        </UButton>
      </div>
    </template>
  </UModal>
</template>

<style scoped>
.actions {
  display: flex;
  justify-content: flex-end;
  gap: var(--space-2);
  width: 100%;
}
</style>
