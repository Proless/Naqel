<script setup lang="ts">
import { useI18n } from 'vue-i18n'
import { useToast } from '@nuxt/ui/composables'
import { onMounted, ref, watch } from 'vue'
import ConfirmDialog from '../common/ConfirmDialog.vue'
import PageSheet from '../common/PageSheet.vue'
import SmallRow from '../common/SmallRow.vue'
import { copyText } from '../../lib/clipboard'
import { absoluteTime } from '../../lib/format'
import { messageOf } from '../../lib/errors'
import { useKeys, type ApiKeyInfo, type NewApiKey } from '../../stores/keys'
import { useServer } from '../../stores/server'

// The server's API keys, which apps and scripts use instead of the password: made with a name saying what uses it,
// shown only once, and removed so what used it can't any more. A sheet of the page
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
    error.value = messageOf(failure)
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
    nameError.value = messageOf(failure)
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
  <PageSheet id="keys" :title="t('access.keys.title')" :description="t('access.keys.description')">
    <template #actions>
      <AppButton kind="secondary" icon="i-lucide-plus" @click="creating = true">{{ t('access.keys.new') }}</AppButton>
    </template>
    <div v-if="error" class="keys__state">
      <UAlert color="error" variant="subtle" icon="i-lucide-circle-x" :title="t('access.keys.listFailed')" :description="error" :actions="[{ label: t('common.tryAgain'), color: 'neutral', variant: 'outline', onClick: load }]" />
    </div>
    <div v-else-if="!keys.loaded" class="keys__state" aria-busy="true" :aria-label="t('access.keys.loading')"><USkeleton class="h-10 w-full" /></div>
    <p v-else-if="keys.all.length === 0" class="keys__state">
      {{ t('access.keys.none') }} <template v-if="!server.access?.passwordSet">{{ t('access.keys.noneWithoutPassword') }}</template>
    </p>
    <ul v-else>
      <SmallRow v-for="key in keys.all" :key="key.id" :title="key.name" :data-key="key.name">
        <template #lead><UIcon name="i-lucide-key-round" aria-hidden="true" /></template>
        <span>{{ t('access.keys.made', { date: absoluteTime(new Date(key.created)) }) }}</span>
        <template #actions>
          <AppButton
            kind="quiet"
            icon="i-lucide-trash-2"
            :aria-label="t('access.keys.remove', { name: key.name })"
            @click="
              removing = key;
              removeOpen = true
            "
          />
        </template>
      </SmallRow>
    </ul>
  </PageSheet>

  <AppDialog
    v-model:open="creating"
    :title="made ? t('access.keys.copyNow') : t('access.keys.new')"
    :description="made ? t('access.keys.copyNowDescription') : undefined"
  >
    <template #body>
      <div v-if="made" class="made">
        <UInput :model-value="made.key" dir="auto" readonly :aria-label="t('access.keys.theKey')" class="w-full" @focus="($event.target as HTMLInputElement).select()" />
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
.keys__state {
  padding: var(--space-4);
  color: var(--color-text-muted);
}
.keys__dialog-actions {
  display: flex;
  flex-wrap: wrap;
  justify-content: flex-end;
  gap: var(--space-2);
  width: 100%;
}
.made {
  display: flex;
  gap: var(--space-2);
}
</style>
