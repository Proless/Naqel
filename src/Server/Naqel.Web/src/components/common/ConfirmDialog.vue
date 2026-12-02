<script setup lang="ts">
import { ref } from 'vue'

// Asks before something that can't be undone: the title says what happens, the description what follows, and the
// button does it. While it's being done the button waits; an error stays in the dialog.
const open = defineModel<boolean>('open', { default: false })
const props = defineProps<{ title: string; description?: string; action: string; danger?: boolean; run: () => Promise<unknown> }>()
const busy = ref(false)
const problem = ref<string | null>(null)

async function confirm(): Promise<void> {
  busy.value = true
  problem.value = null
  try {
    await props.run()
    open.value = false
  } catch (error) {
    problem.value = error instanceof Error ? error.message : String(error)
  } finally {
    busy.value = false
  }
}
</script>

<template>
  <UModal v-model:open="open" :title="title" :description="description" :ui="{ content: 'sm:max-w-md' }" @after:leave="problem = null">
    <template v-if="problem || $slots.default" #body>
      <slot />
      <p v-if="problem" class="confirm__error" role="alert">{{ problem }}</p>
    </template>
    <template #footer>
      <div class="confirm__actions">
        <UButton color="neutral" variant="outline" @click="open = false">Cancel</UButton>
        <UButton :color="danger ? 'error' : 'primary'" :loading="busy" @click="confirm">{{ action }}</UButton>
      </div>
    </template>
  </UModal>
</template>

<style scoped>
.confirm__error {
  color: var(--color-danger);
}
.confirm__actions {
  display: flex;
  justify-content: flex-end;
  gap: var(--space-2);
  width: 100%;
}
</style>
