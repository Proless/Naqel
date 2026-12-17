<script setup lang="ts">
import { useI18n } from 'vue-i18n'
import { useToast } from '@nuxt/ui/composables'
import { computed, ref, toRef, watch } from 'vue'
import PasswordInput from '../access/PasswordInput.vue'
import { NaqelError } from '../../api/client'
import { jobName } from '../../lib/format'
import { useTransfers } from '../../stores/transfers'
import { useQuestions } from '../../stores/questions'
import { translatePluginMessage } from '../../i18n/plugins'

// A plugin's question, as the desktop asks it: a text, a secret, a choice, a confirmation, a page to open, or a
// captcha. It opens by itself for the oldest one waiting, on any page; "Later" puts that one aside until it's opened
// again, through the questions store's ask.
const questions = useQuestions()
const transfers = useTransfers()
const toast = useToast()
const { t } = useI18n()

const asideId = ref<string | null>(null)
const chosenId = toRef(questions, 'chosen')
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
// In the words of the plugin asking, where it names them
const title = computed(() => (question.value ? translatePluginMessage(question.value.pluginId, request.value?.key && `${request.value.key}.title`, request.value!.title, request.value!.arguments) : ''))
const message = computed(() =>
  question.value && request.value?.message ? translatePluginMessage(question.value.pluginId, request.value.key && `${request.value.key}.message`, request.value.message, request.value.arguments) : undefined,
)
const kind = computed(() => request.value?.kind)
// A choice by its title, where the plugin gives one, in its words
const choices = computed(() =>
  (request.value?.choices ?? []).map((choice) => ({
    label: translatePluginMessage(
      question.value?.pluginId,
      request.value?.key && `${request.value.key}.choices.${choice}`,
      request.value?.choiceTitles?.[choice] ?? choice,
    ),
    value: choice,
  })),
)
const job = computed(() => (request.value?.jobId ? transfers.get(request.value.jobId) : undefined))
const image = computed(() =>
  request.value?.image && request.value.imageType ? `data:${request.value.imageType};base64,${String(request.value.image)}` : null,
)
const needsText = computed(() => kind.value === 'Text' || kind.value === 'Captcha' || kind.value === 'OpenUrl')

async function send(value: string | null): Promise<void> {
  if (!question.value) return
  if (value !== null && kind.value !== 'Confirm' && !value.trim()) {
    problem.value = t('questions.typeOrChoose')
    return
  }
  sending.value = true
  try {
    await questions.answer(question.value.id, value)
    chosenId.value = null
  } catch (error) {
    problem.value = error instanceof NaqelError ? error.message : String(error)
    if (error instanceof NaqelError && error.code === 'NotFound') {
      toast.add({ color: 'info', icon: 'i-lucide-info', title: t('questions.alreadyAnswered') })
    }
  } finally {
    sending.value = false
  }
}
</script>

<template>
  <AppDialog size="sm" v-model:open="open" :title="title" :description="message" >
    <template #body>
      <form v-if="request" id="question" class="question" novalidate @submit.prevent="send(kind === 'Confirm' ? 'yes' : answer)">
        <p v-if="job" class="question__job">{{ t('questions.for', { name: jobName(job) }) }}</p>
        <img v-if="image" :src="image" :alt="t('questions.image')" class="question__image" />
        <AppButton kind="secondary" v-if="request.url" :to="request.url" target="_blank" rel="noopener noreferrer" icon="i-lucide-external-link" >
          Open the page
        </AppButton>
        <UFormField v-if="needsText" :label="kind === 'OpenUrl' ? t('questions.fromPage') : t('questions.answer')" :error="problem ?? undefined">
          <UInput v-model="answer" dir="auto" class="w-full" autofocus />
        </UFormField>
        <UFormField v-else-if="kind === 'Secret'" :label="t('questions.answer')" :error="problem ?? undefined">
          <PasswordInput v-model="answer" autocomplete="off" autofocus />
        </UFormField>
        <URadioGroup v-else-if="kind === 'Choice'" v-model="answer" :items="choices" :legend="t('questions.chooseOne')" />
        <p v-if="problem && !needsText && kind !== 'Secret'" class="question__error" role="alert">{{ problem }}</p>
      </form>
    </template>
    <template #footer>
      <div class="question__actions">
        <AppButton kind="quiet" @click="open = false">{{ t('questions.later') }}</AppButton>
        <AppButton kind="secondary" class="ms-auto" :disabled="sending" @click="send(null)">{{ kind === 'Confirm' ? t('questions.no') : t('questions.decline') }}</AppButton>
        <AppButton type="submit" form="question" :loading="sending">{{ kind === 'Confirm' ? t('questions.yes') : t('questions.send') }}</AppButton>
      </div>
    </template>
  </AppDialog>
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
  border: var(--line-thin) solid var(--color-border);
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
