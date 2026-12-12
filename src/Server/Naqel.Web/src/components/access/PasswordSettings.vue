<script setup lang="ts">
import { useI18n } from 'vue-i18n'
import { useToast } from '@nuxt/ui/composables'
import { ref, watch } from 'vue'
import ConfirmDialog from '../common/ConfirmDialog.vue'
import PasswordInput from './PasswordInput.vue'
import SetPasswordDialog from './SetPasswordDialog.vue'
import { useServer } from '../../stores/server'

const { t } = useI18n()

// Whether the server has a password, and setting, changing or removing it; one from the server's configuration is
// changed there, not here
const server = useServer()
const toast = useToast()
const setting = ref(false)
const removing = ref(false)
const current = ref('')
watch(removing, (isOpen) => isOpen && (current.value = ''))

async function remove(): Promise<void> {
  if (!current.value) throw new Error(t('access.password.typeCurrent'))
  await server.setPassword(null, current.value)
  toast.add({ color: 'warning', icon: 'i-lucide-lock-open', title: t('access.password.removed'), description: t('access.password.removedDescription') })
}
</script>

<template>
  <div class="password" data-testid="password-state">
    <UIcon
      :name="server.access?.passwordSet ? 'i-lucide-lock' : 'i-lucide-lock-open'"
      class="password__icon"
      :class="{ 'password__icon--open': !server.access?.passwordSet }"
    />
    <div class="password__about">
      <template v-if="server.access?.passwordFromConfiguration">
        <p class="password__state">{{ t('access.password.fromConfiguration') }}</p>
        <p class="password__more">{{ t('access.password.fromConfigurationMore', { variable: 'NAQEL_PASSWORD' }) }}</p>
      </template>
      <template v-else-if="server.access?.passwordSet">
        <p class="password__state">{{ t('access.password.set') }}</p>
        <p class="password__more">{{ t('access.password.setMore') }}</p>
      </template>
      <template v-else>
        <p class="password__state">{{ t('access.password.none') }}</p>
        <p class="password__more">{{ t('access.password.noneMore') }}</p>
      </template>
    </div>
  </div>
  <div v-if="!server.access?.passwordFromConfiguration" class="password__actions">
    <template v-if="server.access?.passwordSet">
      <AppButton kind="danger-quiet" @click="removing = true">{{ t('access.password.remove') }}</AppButton>
      <AppButton kind="secondary" icon="i-lucide-key-round" @click="setting = true">{{ t('access.password.change') }}</AppButton>
    </template>
    <AppButton v-else icon="i-lucide-lock" @click="setting = true">{{ t('access.password.setPassword') }}</AppButton>
  </div>

  <SetPasswordDialog v-model:open="setting" />
  <ConfirmDialog
    v-model:open="removing"
    :title="t('access.password.removeTitle')"
    :description="t('access.password.removeDescription')"
    :action="t('access.password.remove')"
    danger
    :run="remove"
  >
    <UFormField :label="t('access.password.current')">
      <PasswordInput v-model="current" autocomplete="current-password" autofocus />
    </UFormField>
  </ConfirmDialog>
</template>

<style scoped>
.password {
  display: flex;
  align-items: flex-start;
  gap: var(--space-3);
}
.password__icon {
  flex: none;
  width: var(--icon-lg);
  height: var(--icon-lg);
  margin-top: var(--space-0-5);
  color: var(--color-success);
}
.password__icon--open {
  color: var(--color-warning-icon);
}
.password__state {
  font-weight: var(--weight-medium);
}
.password__more {
  color: var(--color-text-muted);
}
.password__actions {
  display: flex;
  justify-content: flex-end;
  flex-wrap: wrap;
  gap: var(--space-2);
}
</style>
