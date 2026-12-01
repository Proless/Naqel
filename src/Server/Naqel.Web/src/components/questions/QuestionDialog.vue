<script setup lang="ts">
import { useToast } from '@nuxt/ui/composables'
import { computed, ref, watch } from 'vue'
import PasswordInput from '../access/PasswordInput.vue'
import { NaqelError } from '../../api/client'
import { jobName } from '../../lib/format'
import { useDownloads } from '../../stores/downloads'
import { useQuestions } from '../../stores/questions'

// A plugin's question, as the desktop asks it: a text, a secret, a choice, a confirmation, a page to open, or a
// captcha. It opens by itself for the oldest one waiting; "Later" puts that one aside until it's opened again.
const questions = useQuestions()
const downloads = useDownloads()
const toast = useToast()

const asideId = ref<string | null>(null)
const chosenId = ref<string | null>(null)
const question = computed(() =>
  chosenId.value ? (questions.waiting.find((q) => q.id === chosenId.value) ?? null) : questions.waiting.find((q) => q.id !== asideId.value) ?? null,
)
const open = computed({
  get: () => question.value !== null,
  set: (value) => {
    if (!value && question.value) {
      asideId.value = question.value.id
      chosenId.value = null
    }
  },
})

const answer = ref('')
const sending = ref(false)
const problem = ref<string | null>(null)
watch(question, (current) => {
  answer.value = current?.request.choices[0] ?? ''
  problem.value = null
})

const request = computed(() => question.value?.request)
const kind = computed(() => request.value?.kind)
const job = computed(() => (request.value?.jobId ? downloads.get(request.value.jobId) : undefined))
const image = computed(() =>
  request.value?.image && request.value.imageType ? `data:${request.value.imageType};base64,${String(request.value.image)}` : null,
)
const needsText = computed(() => kind.value === 'Text' || kind.value === 'Captcha' || kind.value === 'OpenUrl')

/** Opens a question, such as from a row's answer button */
function ask(id: string): void {
  chosenId.value = id
}
defineExpose({ ask })

async function send(value: string | null): Promise<void> {
  if (!question.value) return
  if (value !== null && kind.value !== 'Confirm' && !value.trim()) {
    problem.value = 'Type or choose an answer, or decline.'
    return
  }
  sending.value = true
  try {
    await questions.answer(question.value.id, value)
    chosenId.value = null
  } catch (error) {
    problem.value = error instanceof NaqelError ? error.message : String(error)
    if (error instanceof NaqelError && error.code === 'NotFound') {
      toast.add({ color: 'info', icon: 'i-lucide-info', title: 'That question was already answered' })
    }
  } finally {
    sending.value = false
  }
}
</script>

<template>
  <UModal v-model:open="open" :title="request?.title ?? ''" :description="request?.message ?? undefined" :ui="{ content: 'sm:max-w-md' }">
    <template #body>
      <form v-if="request" id="question" class="question" novalidate @submit.prevent="send(kind === 'Confirm' ? 'yes' : answer)">
        <p v-if="job" class="question__job">For <strong>{{ jobName(job) }}</strong></p>
        <img v-if="image" :src="image" alt="The image to read, such as a captcha" class="question__image" />
        <UButton v-if="request.url" :to="request.url" target="_blank" rel="noopener noreferrer" icon="i-lucide-external-link" color="neutral" variant="outline">
          Open the page
        </UButton>
        <UFormField v-if="needsText" :label="kind === 'OpenUrl' ? 'When you\'re done, paste what the page gave you' : 'Answer'" :error="problem ?? undefined">
          <UInput v-model="answer" class="w-full" autofocus />
        </UFormField>
        <UFormField v-else-if="kind === 'Secret'" label="Answer" :error="problem ?? undefined">
          <PasswordInput v-model="answer" autocomplete="off" autofocus />
        </UFormField>
        <URadioGroup v-else-if="kind === 'Choice'" v-model="answer" :items="request.choices" legend="Choose one" />
        <p v-if="problem && !needsText && kind !== 'Secret'" class="question__error" role="alert">{{ problem }}</p>
      </form>
    </template>
    <template #footer>
      <div class="question__actions">
        <UButton color="neutral" variant="ghost" @click="open = false">Later</UButton>
        <UButton color="neutral" variant="outline" class="ms-auto" :disabled="sending" @click="send(null)">{{ kind === 'Confirm' ? 'No' : 'Decline' }}</UButton>
        <UButton type="submit" form="question" :loading="sending">{{ kind === 'Confirm' ? 'Yes' : 'Answer' }}</UButton>
      </div>
    </template>
  </UModal>
</template>

<style scoped>
.question {
  display: flex;
  flex-direction: column;
  gap: var(--space-4);
}
.question__job {
  color: var(--color-text-muted);
}
.question__image {
  max-width: 100%;
  border-radius: var(--radius-md);
  border: 1px solid var(--color-border);
}
.question__error {
  color: var(--color-danger);
}
.question__actions {
  display: flex;
  gap: var(--space-2);
  width: 100%;
}
</style>
