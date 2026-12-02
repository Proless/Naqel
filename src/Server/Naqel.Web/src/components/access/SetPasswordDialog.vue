<script setup lang="ts">
import { useToast } from '@nuxt/ui/composables'
import { ref, watch } from 'vue'
import PasswordInput from './PasswordInput.vue'
import { NaqelError } from '../../api/client'
import { useServer } from '../../stores/server'

// Gives a server without a password one, or changes the one it has, which needs the current one; this browser stays
// signed in with the new one, and other sign-ins end
const open = defineModel<boolean>('open', { default: false })
const server = useServer()
const toast = useToast()
// Whether it changes a password, decided when it opens, so it doesn't turn into the other while it closes
const changing = ref(false)

const minLength = 8
const current = ref('')
const password = ref('')
const repeated = ref('')
const errors = ref<{ current?: string; password?: string; repeated?: string; form?: string }>({})
const saving = ref(false)

watch(open, (isOpen) => {
  if (isOpen) {
    changing.value = server.access?.passwordSet ?? false
    current.value = ''
    password.value = ''
    repeated.value = ''
    errors.value = {}
  }
})

function check(field?: 'current' | 'password' | 'repeated'): boolean {
  const found: typeof errors.value = {}
  if (changing.value && !current.value && !field) {
    found.current = 'Type the password the server has now.'
  }
  if (password.value.length < minLength && (field !== 'repeated' || password.value)) {
    found.password = `Use at least ${minLength} characters.`
  }
  if (field !== 'password' && repeated.value !== password.value) {
    found.repeated = "The two passwords aren't the same."
  }
  errors.value = found
  return Object.keys(found).length === 0
}

async function save(): Promise<void> {
  if (!check()) return
  saving.value = true
  try {
    await server.setPassword(password.value, changing.value ? current.value : null)
    open.value = false
    toast.add(
      changing.value
        ? { color: 'success', icon: 'i-lucide-circle-check', title: 'Password changed', description: 'Other browsers sign in again with the new one; API keys keep working.' }
        : { color: 'success', icon: 'i-lucide-circle-check', title: 'The server has a password now', description: 'Apps sign in with it, or with an API key.' },
    )
  } catch (error) {
    const message = error instanceof NaqelError ? error.message : String(error)
    // The server says when the current password is wrong
    errors.value = changing.value && /current password/i.test(message) ? { current: 'That isn\'t the password the server has now.' } : { form: message }
  } finally {
    saving.value = false
  }
}
</script>

<template>
  <UModal
    v-model:open="open"
    :title="changing ? 'Change the password' : 'Set a password'"
    :description="
      changing
        ? 'Browsers signed in with the current one sign in again; this one stays signed in. API keys keep working.'
        : 'From now on, the web UI, the desktop app and other apps need it, or one of the server\'s API keys.'
    "
  >
    <template #body>
      <form id="set-password" class="form" novalidate @submit.prevent="save">
        <UFormField v-if="changing" label="Current password" :error="errors.current">
          <PasswordInput v-model="current" autocomplete="current-password" autofocus />
        </UFormField>
        <UFormField :label="changing ? 'New password' : 'Password'" :help="`At least ${minLength} characters.`" :error="errors.password">
          <PasswordInput v-model="password" autocomplete="new-password" :autofocus="!changing" @blur="check('password')" />
        </UFormField>
        <UFormField :label="changing ? 'New password again' : 'Password again'" :error="errors.repeated">
          <PasswordInput v-model="repeated" autocomplete="new-password" @blur="repeated && check('repeated')" />
        </UFormField>
        <p v-if="errors.form" class="form__error" role="alert">{{ errors.form }}</p>
      </form>
    </template>
    <template #footer>
      <div class="form__actions">
        <UButton color="neutral" variant="outline" @click="open = false">Cancel</UButton>
        <UButton type="submit" form="set-password" :loading="saving">{{ changing ? 'Change password' : 'Set password' }}</UButton>
      </div>
    </template>
  </UModal>
</template>

<style scoped>
.form {
  display: flex;
  flex-direction: column;
  gap: var(--space-4);
}
.form__error {
  color: var(--color-danger);
}
.form__actions {
  display: flex;
  justify-content: flex-end;
  gap: var(--space-2);
  width: 100%;
}
</style>
