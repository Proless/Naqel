<script setup lang="ts">
import { ref, watch } from 'vue'
import BaseButton from '../ui/BaseButton.vue'
import BaseDialog from '../ui/BaseDialog.vue'
import BaseInput from '../ui/BaseInput.vue'
import { NaqelError } from '../../api/client'
import { useServer } from '../../stores/server'
import { useToasts } from '../../composables/useToasts'

// Gives a server without a password one; this browser stays signed in with it
const open = defineModel<boolean>('open', { default: false })
const server = useServer()
const toasts = useToasts()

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
    toasts.show({ tone: 'success', title: 'The server has a password now', description: 'Apps sign in with it, or with an API key.' })
  } catch (error) {
    errors.value = { form: error instanceof NaqelError ? error.message : String(error) }
  } finally {
    saving.value = false
  }
}
</script>

<template>
  <BaseDialog
    v-model:open="open"
    width="form"
    title="Set a password"
    description="From now on, the web UI, the desktop app and other apps need it, or one of the server's API keys."
  >
    <form class="form" novalidate @submit.prevent="save">
      <BaseInput v-model="password" label="Password" type="password" autocomplete="new-password" :help="`At least ${minLength} characters.`" :error="errors.password" autofocus @blur="check('password')" />
      <BaseInput v-model="repeated" label="Password again" type="password" autocomplete="new-password" :error="errors.repeated" @blur="repeated && check('repeated')" />
      <p v-if="errors.form" class="form__error" role="alert">{{ errors.form }}</p>
      <div class="form__actions">
        <BaseButton @click="open = false">Cancel</BaseButton>
        <BaseButton variant="primary" type="submit" :loading="saving">Set password</BaseButton>
      </div>
    </form>
  </BaseDialog>
</template>

<style scoped>
.form {
  display: flex;
  flex-direction: column;
  gap: var(--space-4);
  margin-top: var(--space-6);
}
.form__error {
  color: var(--color-danger);
}
.form__actions {
  display: flex;
  justify-content: flex-end;
  gap: var(--space-2);
}
</style>
