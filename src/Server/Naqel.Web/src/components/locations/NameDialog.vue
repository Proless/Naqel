<script setup lang="ts">
import { ref, watch } from 'vue'
import { useI18n } from 'vue-i18n'
import { messageOf } from '../../lib/errors'

// Asks for a file's or a folder's name, a new one's or another for one that's there, and does with it what it's for; why
// that failed stays in the dialog.
const open = defineModel<boolean>('open', { default: false })
const props = defineProps<{ title: string; action: string; name?: string; run: (name: string) => Promise<unknown> }>()
const { t } = useI18n()

const typed = ref('')
const busy = ref(false)
const problem = ref<string | null>(null)
watch(open, (isOpen) => {
  if (!isOpen) return
  typed.value = props.name ?? ''
  problem.value = null
}, { immediate: true })
watch(typed, () => (problem.value = null))

async function save(): Promise<void> {
  const name = typed.value.trim()
  if (!name) problem.value = t('locations.name.empty')
  else if (/[/\\]/.test(name) || name === '.' || name === '..') problem.value = t('files.notAName')
  if (problem.value) return
  busy.value = true
  try {
    await props.run(name)
    open.value = false
  } catch (error) {
    problem.value = messageOf(error)
  } finally {
    busy.value = false
  }
}
</script>

<template>
  <AppDialog v-model:open="open" size="sm" :title="title">
    <template #body>
      <form id="name-form" novalidate @submit.prevent="save">
        <UFormField :label="t('files.name')" :error="problem ?? undefined">
          <UInput v-model="typed" dir="auto" autocomplete="off" autofocus class="w-full" />
        </UFormField>
      </form>
    </template>
    <template #footer>
      <div class="actions">
        <AppButton kind="secondary" @click="open = false">{{ t('common.cancel') }}</AppButton>
        <AppButton type="submit" form="name-form" :loading="busy">{{ action }}</AppButton>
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
