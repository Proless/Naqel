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
import { transferName } from '../../lib/format'
import { itemsChoices } from '../../lib/inspections'
import { settingError, shownDrafts, type SettingDraft } from '../../lib/settings'
import { blocksOf, defaultAction, fieldsOf, knownBlocks, viewDrafts, viewValues, type ViewAction } from '../../lib/views'
import { messageOf } from '../../lib/errors'
import { useTransfers } from '../../stores/transfers'
import { usePrompts } from '../../stores/prompts'
import { pluginMessages, translatePluginMessage } from '../../i18n/plugins'

// A plugin's prompt, drawn from its view as a page's is: what it's about (a title, a picture, such as a video's or a
// captcha's, and facts), its blocks, such as a text, and its fields, two beside each other where there are several,
// worded under its key; its buttons are its responses, at the dialog's foot after Later and Decline, each sent with
// what's typed and chosen once the fields are right, and one with a web page opens it. Enter in a field presses its
// first primary button. It opens by itself for the oldest one waiting, on any page; Later puts that one aside until
// it's opened again, through the prompts store's show.
const prompts = usePrompts()
const store = useTransfers()
const toast = useToast()
const { t } = useI18n()

const asideId = ref<string | null>(null)
const chosenId = toRef(prompts, 'chosen')
const prompt = computed(() =>
  chosenId.value ? (prompts.waiting.find((each) => each.id === chosenId.value) ?? null) : prompts.waiting.find((each) => each.id !== asideId.value) ?? null,
)
// It opens just after its prompt is there: only then has the button that signs in, off until it came, the focus again,
// which goes back to where it was as the dialog opened
const there = ref(false)
watch(
  () => prompt.value !== null,
  (value) => (there.value = value),
  { immediate: true, flush: 'post' },
)
const open = computed({
  get: () => there.value,
  set: (value) => {
    if (!value && prompt.value) {
      asideId.value = prompt.value.id
      chosenId.value = null
    }
  },
})

const request = computed(() => prompt.value?.request)
const pluginId = computed(() => prompt.value?.pluginId ?? null)
const prefix = computed(() => request.value?.key ?? '')
const view = computed(() => request.value?.view ?? null)
const title = computed(() => (prompt.value ? prompts.titleOf(prompt.value) : ''))
const transfer = computed(() => (request.value?.transferId ? store.get(request.value.transferId) : undefined))
const image = computed(() => (view.value?.image && view.value.imageType ? `data:${view.value.imageType};base64,${String(view.value.image)}` : null))
const facts = computed(() => factsLine(view.value?.facts, pluginId.value))
// Its blocks but its buttons, which are the dialog's, drawn without buttons, as a table's rows have none in a prompt
const blocks = computed(() => blocksOf(view.value, knownBlocks))
const buttons = computed(() => (view.value?.blocks ?? []).flatMap((block) => (block.type === 'actions' ? block.actions : [])))

const drafts = ref<SettingDraft[]>([])
const chosen = ref<Record<string, string[]>>({})
const errors = ref<Record<string, string | null>>({})
const fields = computed(() => shownDrafts(drafts.value))
const wide = computed(() => wideFields(fields.value.map((draft) => draft.definition)))
// The button pressed until the response is sent, '' while declining
const sending = ref<string | null>(null)
const problem = ref<string | null>(null)

// Another prompt starts afresh; its plugin's words can come after it, which keeps what's typed
watch(
  () => prompt.value?.id,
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

/** Responds with a button, once what's typed is right, or declines with none. */
async function send(action: ViewAction | null): Promise<void> {
  if (!prompt.value || sending.value !== null) return
  if (action && !fields.value.map(check).every(Boolean)) return
  sending.value = action?.key ?? ''
  problem.value = null
  try {
    await prompts.respond(prompt.value.id, action?.key ?? null, action ? viewValues(drafts.value, view.value, chosen.value) : {})
    chosenId.value = null
  } catch (error) {
    problem.value = messageOf(error)
    if (error instanceof NaqelError && error.code === 'NotFound') {
      toast.add({ color: 'info', icon: 'i-lucide-info', title: t('prompts.alreadyResponded') })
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
  <AppDialog size="md" v-model:open="open" :title="title" :description="transfer ? t('prompts.for', { name: transferName(transfer) }) : undefined">
    <template #body>
      <form v-if="request" class="prompt" novalidate @submit.prevent @keydown.enter="enter">
        <div v-if="view?.title || image || facts" class="prompt__about">
          <img v-if="image" :src="image" :alt="view?.title ? '' : t('prompts.image')" class="prompt__image" :class="{ 'prompt__image--beside': view?.title }" />
          <div v-if="view?.title || facts" class="prompt__what">
            <p v-if="view?.title" class="prompt__title"><bdi>{{ view.title }}</bdi></p>
            <p v-if="facts" class="prompt__facts">{{ facts }}</p>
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
        <p v-if="problem" class="prompt__error" role="alert">{{ problem }}</p>
      </form>
    </template>
    <template #footer>
      <div class="prompt__actions">
        <AppButton kind="quiet" @click="open = false">{{ t('prompts.later') }}</AppButton>
        <AppButton kind="secondary" class="ms-auto" :loading="sending === ''" :disabled="sending !== null" @click="send(null)">{{ t('prompts.decline') }}</AppButton>
        <ViewActions :actions="buttons" :plugin-id="pluginId" :prefix="prefix" :pressing="sending === null ? null : { action: sending, rows: [] }" @press="send" />
      </div>
    </template>
  </AppDialog>
</template>

<style scoped>
.prompt {
  display: flex;
  flex-direction: column;
  gap: var(--space-4);
}
.prompt__about {
  display: flex;
  align-items: flex-start;
  gap: var(--space-3);
}
.prompt__image {
  max-width: 100%;
  border-radius: var(--radius-md);
  border: var(--line-thin) solid var(--color-border);
}
/* A picture beside a title, such as a video's, is small; one alone, such as a captcha, as it is */
.prompt__image--beside {
  flex: none;
  width: var(--thumbnail-width);
  aspect-ratio: 16 / 9;
  object-fit: cover;
  border-radius: var(--radius-sm);
}
.prompt__what {
  flex: 1;
  min-width: 0;
}
.prompt__title {
  font-weight: var(--weight-medium);
  overflow-wrap: anywhere;
}
.prompt__facts {
  color: var(--color-text-muted);
  font-size: var(--text-xs);
}
.prompt__error {
  color: var(--color-danger);
}
.prompt__actions {
  display: flex;
  flex-wrap: wrap;
  gap: var(--space-2);
  width: 100%;
}
</style>
