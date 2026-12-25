<script setup lang="ts">
import { useI18n } from 'vue-i18n'
import { useToast } from '@nuxt/ui/composables'
import { computed, ref, toRef, watch } from 'vue'
import FieldGroup from '../common/FieldGroup.vue'
import SettingField from '../settings/SettingField.vue'
import PluginBlocks from '../views/PluginBlocks.vue'
import ViewActions from '../views/ViewActions.vue'
import { NaqelError } from '../../api/client'
import { factsLine } from '../../lib/facts'
import { wideFields } from '../../lib/field-layout'
import { jobName } from '../../lib/format'
import { itemsChoices } from '../../lib/inspections'
import { settingError, shownDrafts, type SettingDraft } from '../../lib/settings'
import { blocksOf, defaultAction, fieldsOf, knownBlocks, viewDrafts, viewValues, type ViewAction } from '../../lib/views'
import { messageOf } from '../../lib/errors'
import { useTransfers } from '../../stores/transfers'
import { useQuestions } from '../../stores/questions'
import { pluginMessages, translatePluginMessage } from '../../i18n/plugins'

// A plugin's question, drawn from its view as a page's is: what it's about (a title, a picture, such as a video's or a
// captcha's, and facts), its blocks, such as a text, and its fields, two beside each other where there are several,
// worded under its key; its buttons are its answers, at the dialog's foot after Later and Decline, each sent with
// what's typed and chosen once the fields are right, and one with a web page opens it. Enter in a field presses its
// first primary button. It opens by itself for the oldest one waiting, on any page; Later puts that one aside until
// it's opened again, through the questions store's ask.
// Parts: part-question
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

const request = computed(() => question.value?.request)
const pluginId = computed(() => question.value?.pluginId ?? null)
const prefix = computed(() => request.value?.key ?? '')
const view = computed(() => request.value?.view ?? null)
// In the words of the plugin asking, where it has them
const title = computed(() => (request.value ? translatePluginMessage(pluginId.value, `${request.value.key}.title`, request.value.title, request.value.arguments) : ''))
const job = computed(() => (request.value?.jobId ? transfers.get(request.value.jobId) : undefined))
const image = computed(() => (view.value?.image && view.value.imageType ? `data:${view.value.imageType};base64,${String(view.value.image)}` : null))
const facts = computed(() => factsLine(view.value?.facts, pluginId.value))
// Its blocks but its buttons, which are the dialog's, drawn without buttons, as a table's rows have none in a question
const blocks = computed(() => blocksOf(view.value, knownBlocks))
const buttons = computed(() => (view.value?.blocks ?? []).flatMap((block) => (block.type === 'actions' ? block.actions : [])))

const drafts = ref<SettingDraft[]>([])
const chosen = ref<Record<string, string[]>>({})
const errors = ref<Record<string, string | null>>({})
const fields = computed(() => shownDrafts(drafts.value))
const wide = computed(() => wideFields(fields.value.map((draft) => draft.definition)))
// The button pressed until the answer is sent, '' while declining
const sending = ref<string | null>(null)
const problem = ref<string | null>(null)

// Another question starts afresh; its plugin's words can come after it, which keeps what's typed
watch(
  () => question.value?.id,
  () => {
    drafts.value = viewDrafts(fieldsOf(view.value), pluginId.value, prefix.value)
    chosen.value = itemsChoices(view.value)
    errors.value = {}
    problem.value = null
  },
  { immediate: true },
)
watch(pluginMessages, () => {
  if (view.value) drafts.value = viewDrafts(fieldsOf(view.value), pluginId.value, prefix.value, drafts.value)
})

function check(draft: SettingDraft): boolean {
  errors.value[draft.definition.key] = settingError(draft)
  return !errors.value[draft.definition.key]
}

/** Answers with a button, once what's typed is right, or declines with none. */
async function send(action: ViewAction | null): Promise<void> {
  if (!question.value || sending.value !== null) return
  if (action && !fields.value.map(check).every(Boolean)) return
  sending.value = action?.key ?? ''
  problem.value = null
  try {
    await questions.answer(question.value.id, action?.key ?? null, action ? viewValues(drafts.value, view.value, chosen.value) : {})
    chosenId.value = null
  } catch (error) {
    problem.value = messageOf(error)
    if (error instanceof NaqelError && error.code === 'NotFound') {
      toast.add({ color: 'info', icon: 'i-lucide-info', title: t('questions.alreadyAnswered') })
    }
  } finally {
    sending.value = null
  }
}

// Enter in a field, not in a list that opens, presses the first primary button
function enter(event: KeyboardEvent): void {
  const target = event.target
  if (!(target instanceof HTMLInputElement) || ['checkbox', 'radio', 'button', 'submit'].includes(target.type) || event.isComposing) return
  const action = defaultAction(view.value)
  if (!action) return
  event.preventDefault()
  void send(action)
}
</script>

<template>
  <AppDialog size="md" v-model:open="open" :title="title" :description="job ? t('questions.for', { name: jobName(job) }) : undefined">
    <template #body>
      <form v-if="request" class="question part-question" novalidate @submit.prevent @keydown.enter="enter">
        <div v-if="view?.title || image || facts" class="question__about">
          <img v-if="image" :src="image" :alt="view?.title ? '' : t('questions.image')" class="question__image" :class="{ 'question__image--beside': view?.title }" />
          <div v-if="view?.title || facts" class="question__what">
            <p v-if="view?.title" class="question__title" dir="auto">{{ view.title }}</p>
            <p v-if="facts" class="question__facts">{{ facts }}</p>
          </div>
        </div>
        <PluginBlocks :blocks="blocks" :plugin-id="pluginId" :chosen="chosen" @choose="(key, ids) => (chosen[key] = ids)">
          <template #fields>
            <FieldGroup v-if="fields.length > 0" layout="grid">
              <SettingField
                v-for="(draft, index) in fields"
                :key="draft.definition.key"
                v-model="draft.value"
                :draft="draft"
                :error="errors[draft.definition.key]"
                :class="{ 'field--half': fields.length > 1 && !wide[index] }"
                :data-setting="draft.definition.key"
                @blur="check(draft)"
              />
            </FieldGroup>
          </template>
        </PluginBlocks>
        <p v-if="problem" class="question__error" role="alert">{{ problem }}</p>
      </form>
    </template>
    <template #footer>
      <div class="question__actions">
        <AppButton kind="quiet" @click="open = false">{{ t('questions.later') }}</AppButton>
        <AppButton kind="secondary" class="ms-auto" :loading="sending === ''" :disabled="sending !== null" @click="send(null)">{{ t('questions.decline') }}</AppButton>
        <ViewActions :actions="buttons" :plugin-id="pluginId" :prefix="prefix" :pressing="sending === null ? null : { action: sending, row: null }" @press="send" />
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
.question__about {
  display: flex;
  align-items: flex-start;
  gap: var(--space-3);
}
.question__image {
  max-width: 100%;
  border-radius: var(--radius-md);
  border: var(--line-thin) solid var(--color-border);
}
/* A picture beside a title, such as a video's, is small; one alone, such as a captcha, as it is */
.question__image--beside {
  flex: none;
  width: var(--thumbnail-width);
  aspect-ratio: 16 / 9;
  object-fit: cover;
  border-radius: var(--radius-sm);
}
.question__what {
  flex: 1;
  min-width: 0;
}
.question__title {
  font-weight: var(--weight-medium);
  overflow-wrap: anywhere;
}
.question__facts {
  color: var(--color-text-muted);
  font-size: var(--text-xs);
}
.question__error {
  color: var(--color-danger);
}
.question__actions {
  display: flex;
  flex-wrap: wrap;
  gap: var(--space-2);
  width: 100%;
}
</style>
