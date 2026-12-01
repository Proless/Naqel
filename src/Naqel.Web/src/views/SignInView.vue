<script setup lang="ts">
import { ref } from 'vue'
import { useRoute, useRouter } from 'vue-router'
import { NAlert, NButton, NCard, NForm, NFormItem, NInput } from 'naive-ui'
import { NaqelError } from '../api/client'
import { useNaqel } from '../state/naqel'

const naqel = useNaqel()
const router = useRouter()
const route = useRoute()

const password = ref('')
const signingIn = ref(false)
const problem = ref<string | null>(null)

async function signIn(): Promise<void> {
  signingIn.value = true
  problem.value = null
  try {
    await naqel.signIn(password.value)
    await router.replace(typeof route.query.next === 'string' ? route.query.next : '/')
  } catch (error) {
    problem.value =
      error instanceof NaqelError && error.code === 'Unauthorized'
        ? "That isn't the server's password."
        : error instanceof Error
          ? error.message
          : String(error)
  } finally {
    signingIn.value = false
  }
}
</script>

<template>
  <div class="page">
    <NCard title="Sign in to Naqel" class="card">
      <NForm @submit.prevent="signIn">
        <NFormItem label="Password" :show-feedback="false">
          <NInput
            v-model:value="password"
            type="password"
            show-password-on="click"
            placeholder="The server's password"
            autofocus
            :input-props="{ autocomplete: 'current-password', name: 'password' }"
          />
        </NFormItem>
        <NAlert v-if="problem" type="error" class="problem" data-testid="problem">{{ problem }}</NAlert>
        <NButton attr-type="submit" type="primary" block :loading="signingIn" :disabled="!password" class="submit">
          Sign in
        </NButton>
      </NForm>
    </NCard>
  </div>
</template>

<style scoped>
.page {
  min-height: 100vh;
  display: flex;
  align-items: center;
  justify-content: center;
  padding: 16px;
}
.card {
  max-width: 380px;
}
.problem,
.submit {
  margin-top: 16px;
}
</style>
