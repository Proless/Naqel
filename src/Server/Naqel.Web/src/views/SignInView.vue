<script setup lang="ts">
import { ref } from 'vue'
import { useRoute, useRouter } from 'vue-router'
import PasswordInput from '../components/access/PasswordInput.vue'
import Wordmark from '../components/layout/Wordmark.vue'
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
  <!-- Lapis under the ornament, as the spine is, with the form on a leaf of parchment (ADR-0025) -->
  <main class="sign-in">
    <div class="sign-in__pattern" aria-hidden="true"><div class="ornament" /></div>
    <UCard class="sign-in__card" :ui="{ root: 'sign-in__leaf' }">
      <!-- The desktop app's window is signed in by the app; outside it, there's nothing to sign in with -->
      <div v-if="server.access?.desktop" class="sign-in__form" data-testid="desktop-only">
        <div class="sign-in__brand"><Wordmark /><span class="sr-only">Naqel</span></div>
        <h1 class="sign-in__title headline">Open Naqel from its window</h1>
        <p class="sign-in__text">This is the Naqel desktop app's own page, for its window only. Open Naqel from its icon in the tray, or start it again.</p>
      </div>
      <form v-else class="sign-in__form" novalidate @submit.prevent="signIn">
        <div class="sign-in__brand"><Wordmark /><span class="sr-only">Naqel</span></div>
        <h1 class="sign-in__title headline">Sign in</h1>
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
  position: relative;
  isolation: isolate;
  display: flex;
  align-items: center;
  justify-content: center;
  min-height: 100vh;
  padding: var(--space-4);
  background:
    radial-gradient(ellipse at 50% 35%, var(--color-nav-raised) 0%, transparent 60%),
    var(--color-nav);
}
.sign-in__pattern {
  position: absolute;
  inset: 0;
  z-index: -1;
  -webkit-mask-image: radial-gradient(ellipse at center, transparent 20%, black 75%);
  mask-image: radial-gradient(ellipse at center, transparent 20%, black 75%);
}
.sign-in__pattern .ornament {
  --ornament-color: var(--color-nav-ornament);
  --ornament-scale: calc(4 / 3);
  position: absolute;
  inset: 0;
}
.sign-in__card {
  width: 100%;
  max-width: var(--form-width);
  animation: reveal-in var(--duration-reveal) var(--ease-reveal) both;
}
:deep(.sign-in__leaf) {
  border-top: var(--line-thick) solid var(--color-accent);
  border-radius: var(--radius-md);
  background: var(--color-surface-raised);
  box-shadow: var(--shadow-lg);
}
.sign-in__form {
  display: flex;
  flex-direction: column;
  gap: var(--space-4);
  padding: var(--space-4) var(--space-2) var(--space-2);
}
.sign-in__brand {
  padding-bottom: var(--space-4);
  border-bottom: var(--line-thick) double var(--color-border-strong);
}
.sign-in__title {
  margin-top: var(--space-2);
  font-size: var(--text-2xl);
}
.sign-in__text {
  margin-top: calc(-1 * var(--space-3));
  color: var(--color-text-muted);
}
</style>
