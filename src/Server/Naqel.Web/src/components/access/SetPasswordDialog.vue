<script setup lang="ts">
import { useToast } from '@nuxt/ui/composables'
import { ref, watch } from 'vue'
import PasswordInput from './PasswordInput.vue'
import { NaqelError } from '../../api/client'
import { useServer } from '../../stores/server'

// Gives a server without a password one; this browser stays signed in with it
const open = defineModel<boolean>('open', { default: false })
const server = useServer()
const toast = useToast()

const minLength = 8
const password = ref('')
const repeated = ref('')
const errors = ref<{ password?: string; repeated?: string; form?: string }>({})
const saving = ref(false)

watch(open, (isOpen) => {
  if (isOpen) {
    password.value = ''
    repeated.value = ''
    errors.value = {}
  }
})

function check(field?: 'password' | 'repeated'): boolean {
  const found: typeof errors.value = {}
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
    await server.setPassword(password.value)
    open.value = false
    toast.add({ color: 'success', icon: 'i-lucide-circle-check', title: 'The server has a password now', description: 'Apps sign in with it, or with an API key.' })
  } catch (error) {
    errors.value = { form: error instanceof NaqelError ? error.message : String(error) }
  } finally {
    saving.value = false
  }
}
</script>

<template>
  <UModal
    v-model:open="open"
    title="Set a password"
    description="From now on, the web UI, the desktop app and other apps need it, or one of the server's API keys."
  >
    <template #body>
      <form id="set-password" class="form" novalidate @submit.prevent="save">
        <UFormField label="Password" :help="`At least ${minLength} characters.`" :error="errors.password">
          <PasswordInput v-model="password" autocomplete="new-password" autofocus @blur="check('password')" />
        </UFormField>
        <UFormField label="Password again" :error="errors.repeated">
          <PasswordInput v-model="repeated" autocomplete="new-password" @blur="repeated && check('repeated')" />
        </UFormField>
        <p v-if="errors.form" class="form__error" role="alert">{{ errors.form }}</p>
      </form>
    </template>
    <template #footer>
      <div class="form__actions">
        <UButton color="neutral" variant="outline" @click="open = false">Cancel</UButton>
        <UButton type="submit" form="set-password" :loading="saving">Set password</UButton>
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
