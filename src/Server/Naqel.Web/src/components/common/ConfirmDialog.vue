<script setup lang="ts">
import { ref } from 'vue'
import { useI18n } from 'vue-i18n'
import { messageOf } from '../../lib/errors'

// Asks before something that can't be undone: the title says what happens, the description what follows, and the
// button does it. While it's being done the button waits; an error stays in the dialog.
const open = defineModel<boolean>('open', { default: false })
const props = defineProps<{ title: string; description?: string; action: string; danger?: boolean; run: () => Promise<unknown> }>()
const { t } = useI18n()
const busy = ref(false)
const problem = ref<string | null>(null)

async function confirm(): Promise<void> {
  busy.value = true
  problem.value = null
  try {
    await props.run()
    open.value = false
  } catch (error) {
    problem.value = messageOf(error)
  } finally {
    busy.value = false
  }
}
</script>

<template>
  <AppDialog size="sm" v-model:open="open" :title="title" :description="description" @after:leave="problem = null">
    <template v-if="problem || $slots.default" #body>
      <slot />
      <p v-if="problem" class="confirm__error" role="alert">{{ problem }}</p>
    </template>
    <template #footer>
      <div class="confirm__actions">
        <AppButton kind="secondary" @click="open = false">{{ t('common.cancel') }}</AppButton>
        <AppButton :kind="danger ? 'danger' : 'primary'" :loading="busy" @click="confirm">{{ action }}</AppButton>
      </div>
    </template>
  </AppDialog>
</template>

<style scoped>
.confirm__error {
  color: var(--color-danger);
}
.confirm__actions {
  display: flex;
  flex-wrap: wrap;
  justify-content: flex-end;
  gap: var(--space-2);
  width: 100%;
}
</style>
