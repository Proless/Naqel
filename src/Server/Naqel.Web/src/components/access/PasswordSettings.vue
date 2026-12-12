<script setup lang="ts">
import { useToast } from '@nuxt/ui/composables'
import { ref, watch } from 'vue'
import ConfirmDialog from '../common/ConfirmDialog.vue'
import PasswordInput from './PasswordInput.vue'
import SetPasswordDialog from './SetPasswordDialog.vue'
import { useServer } from '../../stores/server'

// Whether the server has a password, and setting, changing or removing it; one from the server's configuration is
// changed there, not here
const server = useServer()
const toast = useToast()
const setting = ref(false)
const removing = ref(false)
const current = ref('')
watch(removing, (isOpen) => isOpen && (current.value = ''))

async function remove(): Promise<void> {
  if (!current.value) throw new Error('Type the password the server has now.')
  await server.setPassword(null, current.value)
  toast.add({ color: 'warning', icon: 'i-lucide-lock-open', title: 'The server has no password now', description: 'Anyone who can reach it can use it.' })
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
        <p class="password__state">The server has a password from its configuration.</p>
        <p class="password__more">It's changed where it's set, such as <span class="numeric">NAQEL_PASSWORD</span>, and the server started again.</p>
      </template>
      <template v-else-if="server.access?.passwordSet">
        <p class="password__state">The server has a password.</p>
        <p class="password__more">The web UI and apps sign in with it, or with an API key.</p>
      </template>
      <template v-else>
        <p class="password__state">The server has no password.</p>
        <p class="password__more">Anyone who can reach it can use it.</p>
      </template>
    </div>
  </div>
  <div v-if="!server.access?.passwordFromConfiguration" class="password__actions">
    <template v-if="server.access?.passwordSet">
      <UButton color="error" variant="ghost" @click="removing = true">Remove password</UButton>
      <UButton color="neutral" variant="outline" icon="i-lucide-key-round" @click="setting = true">Change password</UButton>
    </template>
    <UButton v-else icon="i-lucide-lock" @click="setting = true">Set password</UButton>
  </div>

  <SetPasswordDialog v-model:open="setting" />
  <ConfirmDialog
    v-model:open="removing"
    title="Remove the password?"
    description="Anyone who can reach the server can use it then, without signing in or an API key."
    action="Remove password"
    danger
    :run="remove"
  >
    <UFormField label="Current password">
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
