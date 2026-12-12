<script setup lang="ts">
import { useI18n } from 'vue-i18n'
import { useToast } from '@nuxt/ui/composables'
import { onMounted, ref, watch } from 'vue'
import ConfirmDialog from '../common/ConfirmDialog.vue'
import { NaqelError } from '../../api/client'
import { copyText } from '../../lib/clipboard'
import { absoluteTime } from '../../lib/format'
import { useKeys, type ApiKeyInfo, type NewApiKey } from '../../stores/keys'
import { useServer } from '../../stores/server'

// The server's API keys, which apps and scripts use instead of the password: made with a name saying what uses it,
// shown only once, and removed so what used it can't any more
const keys = useKeys()
const server = useServer()
const toast = useToast()
const { t } = useI18n()

const error = ref<string | null>(null)
async function load(): Promise<void> {
  error.value = null
  try {
    await keys.load()
  } catch (failure) {
    error.value = failure instanceof NaqelError ? failure.message : String(failure)
  }
}
onMounted(load)

// Making one: its name, then the key, once
const creating = ref(false)
const name = ref('')
const nameError = ref<string | null>(null)
const made = ref<NewApiKey | null>(null)
const making = ref(false)
watch(creating, (isOpen) => {
  if (isOpen) {
    name.value = ''
    nameError.value = null
    made.value = null
  }
})
async function create(): Promise<void> {
  if (!name.value.trim()) {
    nameError.value = t('access.keys.nameMissing')
    return
  }
  making.value = true
  nameError.value = null
  try {
    made.value = await keys.create(name.value.trim())
  } catch (failure) {
    nameError.value = failure instanceof NaqelError ? failure.message : String(failure)
  } finally {
    making.value = false
  }
}
async function copy(): Promise<void> {
  if (!made.value) return
  await copyText(made.value.key)
  toast.add({ color: 'success', icon: 'i-lucide-copy', title: t('access.keys.copied') })
}

const removing = ref<ApiKeyInfo | null>(null)
const removeOpen = ref(false)
</script>

<template>
  <div class="keys">
    <UAlert v-if="error" color="error" variant="subtle" icon="i-lucide-circle-x" :title="t('access.keys.listFailed')" :description="error" :actions="[{ label: t('common.tryAgain'), color: 'neutral', variant: 'outline', onClick: load }]" />
    <div v-else-if="!keys.loaded" aria-busy="true" :aria-label="t('access.keys.loading')"><USkeleton class="h-10 w-full" /></div>
    <p v-else-if="keys.all.length === 0" class="keys__empty">
      {{ t('access.keys.none') }}<template v-if="!server.access?.passwordSet"> {{ t('access.keys.noneWithoutPassword') }}</template>
    </p>
    <ul v-else class="keys__list">
      <li v-for="key in keys.all" :key="key.id" class="keys__key" :data-key="key.name">
        <UIcon name="i-lucide-key-round" class="keys__icon" />
        <div class="keys__about">
          <span class="keys__name">{{ key.name }}</span>
          <span class="keys__created">{{ t('access.keys.made', { date: absoluteTime(new Date(key.created)) }) }}</span>
        </div>
        <AppButton
          kind="quiet"
          icon="i-lucide-trash-2"
          :aria-label="t('access.keys.remove', { name: key.name })"
          @click="
            removing = key;
            removeOpen = true
          "
        />
      </li>
    </ul>
    <div class="keys__actions">
      <AppButton kind="secondary" icon="i-lucide-plus" @click="creating = true">{{ t('access.keys.new') }}</AppButton>
    </div>
  </div>

  <AppDialog
    v-model:open="creating"
    :title="made ? t('access.keys.copyNow') : t('access.keys.new')"
    :description="made ? t('access.keys.copyNowDescription') : t('access.keys.newDescription')"
  >
    <template #body>
      <div v-if="made" class="made">
        <UInput :model-value="made.key" dir="auto" readonly :aria-label="t('access.keys.theKey')" class="w-full" :ui="{ base: 'font-(family-name:--font-numeric) text-xs' }" @focus="($event.target as HTMLInputElement).select()" />
        <AppButton kind="secondary" icon="i-lucide-copy" @click="copy">{{ t('access.keys.copy') }}</AppButton>
      </div>
      <form v-else id="new-key" novalidate @submit.prevent="create">
        <UFormField :label="t('access.keys.name')" :help="t('access.keys.nameHelp')" :error="nameError ?? undefined">
          <UInput v-model="name" dir="auto" class="w-full" autocomplete="off" autofocus />
        </UFormField>
      </form>
    </template>
    <template #footer>
      <div class="keys__dialog-actions">
        <AppButton v-if="made" @click="creating = false">{{ t('access.keys.done') }}</AppButton>
        <template v-else>
          <AppButton kind="secondary" @click="creating = false">{{ t('common.cancel') }}</AppButton>
          <AppButton type="submit" form="new-key" :loading="making">{{ t('access.keys.make') }}</AppButton>
        </template>
      </div>
    </template>
  </AppDialog>
  <ConfirmDialog
    v-model:open="removeOpen"
    :title="t('access.keys.removeTitle', { name: removing?.name })"
    :description="t('access.keys.removeDescription')"
    :action="t('access.keys.removeKey')"
    danger
    :run="() => keys.remove(removing!.id)"
  />
</template>

<style scoped>
.keys {
  display: flex;
  flex-direction: column;
  gap: var(--space-3);
}
.keys__empty {
  color: var(--color-text-muted);
}
.keys__list {
  margin: 0;
  padding: 0;
  list-style: none;
  border: var(--line-thin) solid var(--color-border);
  border-radius: var(--radius-md);
}
.keys__key {
  display: flex;
  align-items: center;
  gap: var(--space-3);
  padding-block: var(--space-2);
  padding-inline: var(--space-3) var(--space-2);
  border-bottom: var(--line-thin) solid var(--color-border);
}
.keys__key:last-child {
  border-bottom: none;
}
.keys__icon {
  flex: none;
  color: var(--color-text-muted);
}
.keys__about {
  display: flex;
  flex: 1;
  flex-direction: column;
  min-width: 0;
}
.keys__name {
  font-weight: var(--weight-medium);
  overflow-wrap: anywhere;
}
.keys__created {
  color: var(--color-text-muted);
  font-size: var(--text-xs);
}
.keys__actions,
.keys__dialog-actions {
  display: flex;
  justify-content: flex-end;
  gap: var(--space-2);
  width: 100%;
}
.made {
  display: flex;
  gap: var(--space-2);
}
</style>
