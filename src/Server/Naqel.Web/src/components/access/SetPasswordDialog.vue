<script setup lang="ts">
import FieldGroup from '../common/FieldGroup.vue'
import { useI18n } from 'vue-i18n'
import { useToast } from '@nuxt/ui/composables'
import { ref, watch } from 'vue'
import PasswordInput from './PasswordInput.vue'
import PasswordStrength from './PasswordStrength.vue'
import { NaqelError } from '../../api/client'
import { useServer } from '../../stores/server'

const { t } = useI18n()

// Gives a server without a password one, or changes the one it has, which needs the current one; this browser stays
// signed in with the new one, and other sign-ins end
const open = defineModel<boolean>('open', { default: false })
const server = useServer()
const toast = useToast()
// Whether it changes a password, decided when it opens, so it doesn't turn into the other while it closes
const changing = ref(false)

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

// Asking for a password ends once there's one
watch(password, (typed) => {
  if (typed && errors.value.password) errors.value = { ...errors.value, password: undefined }
})

// Everything when saving, or only the repeated password as its field is left
function check(field?: 'repeated'): boolean {
  const found: typeof errors.value = {}
  if (changing.value && !current.value && !field) {
    found.current = t('access.password.typeCurrent')
  }
  // Any password is taken, however weak; the field only shows how strong it is
  if (!password.value && !field) {
    found.password = t('access.setPassword.enter')
  }
  if (repeated.value !== password.value) {
    found.repeated = t('access.setPassword.notSame')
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
        ? { color: 'success', icon: 'i-lucide-circle-check', title: t('access.setPassword.changed'), description: t('access.setPassword.changedDescription') }
        : { color: 'success', icon: 'i-lucide-circle-check', title: t('access.setPassword.nowSet'), description: t('access.setPassword.nowSetDescription') },
    )
  } catch (error) {
    const message = error instanceof NaqelError ? error.message : String(error)
    // The server says when the current password is wrong
    errors.value = changing.value && /current password/i.test(message) ? { current: t('access.setPassword.wrongCurrent') } : { form: message }
  } finally {
    saving.value = false
  }
}
</script>

<template>
  <AppDialog
    size="lg"
    v-model:open="open"
    :title="changing ? t('access.setPassword.changeTitle') : t('access.setPassword.setTitle')"
    :description="
      changing
        ? t('access.setPassword.changeDescription')
        : t('access.setPassword.setDescription')
    "
  >
    <template #body>
      <form id="set-password" novalidate @submit.prevent="save">
        <FieldGroup layout="grid">
          <UFormField v-if="changing" :label="t('access.setPassword.current')" :error="errors.current">
            <PasswordInput v-model="current" autocomplete="current-password" autofocus />
          </UFormField>
          <UFormField class="field field--half" :label="changing ? t('access.setPassword.newPassword') : t('access.setPassword.password')" :help="t('access.setPassword.hint')" :error="errors.password">
            <PasswordInput v-model="password" autocomplete="new-password" :autofocus="!changing" />
            <PasswordStrength :password="password" />
          </UFormField>
          <UFormField class="field field--half" :label="changing ? t('access.setPassword.newAgain') : t('access.setPassword.again')" :error="errors.repeated">
            <PasswordInput v-model="repeated" autocomplete="new-password" @blur="repeated && check('repeated')" />
          </UFormField>
          <p v-if="errors.form" class="form__error" role="alert">{{ errors.form }}</p>
        </FieldGroup>
      </form>
    </template>
    <template #footer>
      <div class="form__actions">
        <AppButton kind="secondary" @click="open = false">{{ t('common.cancel') }}</AppButton>
        <AppButton type="submit" form="set-password" :loading="saving">{{ changing ? t('access.setPassword.change') : t('access.setPassword.set') }}</AppButton>
      </div>
    </template>
  </AppDialog>
</template>

<style scoped>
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
