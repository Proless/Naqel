<script setup lang="ts">
import { ref } from 'vue'
import { useI18n } from 'vue-i18n'
import { useRoute, useRouter } from 'vue-router'
import PasswordInput from '../components/access/PasswordInput.vue'
import AppLogo from '../components/layout/AppLogo.vue'
import { NaqelError } from '../api/client'
import { useServer } from '../stores/server'
import { messageOf } from '../lib/errors'

const server = useServer()
const router = useRouter()
const route = useRoute()
const { t } = useI18n()

const password = ref('')
const signingIn = ref(false)
const problem = ref<string | null>(null)

async function signIn(): Promise<void> {
  if (!password.value) {
    problem.value = t('signIn.empty')
    return
  }
  signingIn.value = true
  problem.value = null
  try {
    await server.signIn(password.value)
    await router.replace(typeof route.query.next === 'string' ? route.query.next : '/')
  } catch (error) {
    problem.value =
      error instanceof NaqelError && error.code === 'Unauthorized'
        ? t('signIn.wrong')
        : error instanceof NaqelError && error.code === 'TooManyRequests'
          ? t('signIn.tooMany')
          : messageOf(error)
  } finally {
    signingIn.value = false
  }
}
</script>

<template>
  <main class="sign-in">
    <AppLogo />
    <!-- The desktop app's window is signed in by the app; outside it, there's nothing to sign in with -->
    <div v-if="server.access?.desktop" class="sign-in__sheet" data-testid="desktop-only">
      <h1 class="sign-in__title headline">{{ t('signIn.desktopTitle') }}</h1>
      <p class="sign-in__text">{{ t('signIn.desktopText') }}</p>
    </div>
    <form v-else class="sign-in__sheet" novalidate @submit.prevent="signIn">
      <h1 class="sign-in__title headline">{{ t('signIn.title') }}</h1>
      <UFormField :label="t('signIn.password')" :error="problem ?? undefined">
        <PasswordInput v-model="password" autocomplete="current-password" autofocus />
      </UFormField>
      <AppButton type="submit" block :loading="signingIn">{{ t('signIn.submit') }}</AppButton>
    </form>
  </main>
</template>

<style scoped>
.sign-in {
  display: flex;
  flex-direction: column;
  align-items: center;
  justify-content: center;
  gap: var(--space-6);
  min-height: 100dvh;
  padding: var(--space-4);
  background: var(--color-surface-side);
}
.sign-in > * {
  animation: reveal-in var(--duration-reveal) var(--ease-reveal) backwards;
}
.sign-in > :nth-child(2) {
  animation-delay: var(--stagger);
}
.sign-in__sheet {
  display: flex;
  flex-direction: column;
  gap: var(--space-4);
  width: 100%;
  max-width: var(--form-width);
  padding: var(--space-6);
  border: var(--line-thin) solid var(--color-border);
  border-radius: var(--radius-lg);
  background: var(--color-surface-raised);
  box-shadow: var(--shadow-md);
}
.sign-in__title {
  font-size: var(--text-xl);
}
.sign-in__text {
  color: var(--color-text-muted);
}
</style>
