<script setup lang="ts">
import { ref } from 'vue'
import { useRoute, useRouter } from 'vue-router'
import PasswordInput from '../components/access/PasswordInput.vue'
import { NaqelError } from '../api/client'
import { useServer } from '../stores/server'

const server = useServer()
const router = useRouter()
const route = useRoute()

const password = ref('')
const signingIn = ref(false)
const problem = ref<string | null>(null)

async function signIn(): Promise<void> {
  if (!password.value) {
    problem.value = "Enter the server's password."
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
        ? "That isn't the server's password."
        : error instanceof NaqelError && error.code === 'TooManyRequests'
          ? 'Too many tries. Wait a minute, then try again.'
          : error instanceof Error
            ? error.message
            : String(error)
  } finally {
    signingIn.value = false
  }
}
</script>

<template>
  <main class="sign-in">
    <UCard class="sign-in__card">
      <!-- The desktop app's window is signed in by the app; outside it, there's nothing to sign in with -->
      <div v-if="server.access?.desktop" class="sign-in__form" data-testid="desktop-only">
        <div class="sign-in__brand">
          <span class="sign-in__logo" aria-hidden="true"><UIcon name="i-lucide-arrow-down-to-line" /></span>
          <span>Naqel</span>
        </div>
        <h1 class="sign-in__title">Open Naqel from its window</h1>
        <p class="sign-in__text">This is the Naqel desktop app's own page, for its window only. Open Naqel from its icon in the tray, or start it again.</p>
      </div>
      <form v-else class="sign-in__form" novalidate @submit.prevent="signIn">
        <div class="sign-in__brand">
          <span class="sign-in__logo" aria-hidden="true"><UIcon name="i-lucide-arrow-down-to-line" /></span>
          <span>Naqel</span>
        </div>
        <h1 class="sign-in__title">Sign in</h1>
        <p class="sign-in__text">This server has a password.</p>
        <UFormField label="Password" :error="problem ?? undefined">
          <PasswordInput v-model="password" autocomplete="current-password" autofocus />
        </UFormField>
        <UButton type="submit" block :loading="signingIn">Sign in</UButton>
      </form>
    </UCard>
  </main>
</template>

<style scoped>
.sign-in {
  display: flex;
  align-items: center;
  justify-content: center;
  min-height: 100vh;
  padding: var(--space-4);
}
.sign-in__card {
  width: 100%;
  max-width: 380px;
}
.sign-in__form {
  display: flex;
  flex-direction: column;
  gap: var(--space-4);
  padding: var(--space-2);
}
.sign-in__brand {
  display: flex;
  align-items: center;
  gap: var(--space-2);
  font-size: var(--text-lg);
  font-weight: var(--weight-semibold);
}
.sign-in__logo {
  display: inline-flex;
  align-items: center;
  justify-content: center;
  width: 32px;
  height: 32px;
  border-radius: var(--radius-md);
  background: var(--color-accent);
  color: var(--color-accent-text);
  font-size: 18px;
}
.sign-in__title {
  margin-top: var(--space-2);
  font-size: var(--text-xl);
  font-weight: var(--weight-semibold);
}
.sign-in__text {
  margin-top: calc(-1 * var(--space-3));
  color: var(--color-text-muted);
}
</style>
