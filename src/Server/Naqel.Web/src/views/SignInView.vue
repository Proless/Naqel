<script setup lang="ts">
import { ref } from 'vue'
import { useRoute, useRouter } from 'vue-router'
import AppLogo from '../components/layout/AppLogo.vue'
import BaseButton from '../components/ui/BaseButton.vue'
import BaseInput from '../components/ui/BaseInput.vue'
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
    <form class="sign-in__card" novalidate @submit.prevent="signIn">
      <div class="sign-in__brand"><AppLogo /><span>Naqel</span></div>
      <h1 class="sign-in__title">Sign in</h1>
      <p class="sign-in__text">This server has a password.</p>
      <BaseInput v-model="password" label="Password" type="password" autocomplete="current-password" :error="problem" autofocus />
      <BaseButton variant="primary" type="submit" block :loading="signingIn">Sign in</BaseButton>
    </form>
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
  display: flex;
  flex-direction: column;
  gap: var(--space-4);
  width: 100%;
  max-width: 380px;
  padding: var(--space-8);
  border: 1px solid var(--color-border);
  border-radius: var(--radius-lg);
  background: var(--color-bg);
  box-shadow: var(--shadow-sm);
}
.sign-in__brand {
  display: flex;
  align-items: center;
  gap: var(--space-2);
  font-size: var(--text-lg);
  font-weight: var(--weight-semibold);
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
