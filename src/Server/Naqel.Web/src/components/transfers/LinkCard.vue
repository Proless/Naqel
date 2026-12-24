<script setup lang="ts">
import { computed, ref } from 'vue'
import { useI18n } from 'vue-i18n'
import type { InspectedLinkState } from '../../composables/useLinkInspections'
import { provideFieldLayout, wideFields } from '../../lib/field-layout'
import { factsLine } from '../../lib/facts'
import { fieldsForEach } from '../../lib/inspections'
import { shownDrafts, type SettingDraft } from '../../lib/settings'
import { blocksOf, leavesOf, separableItems } from '../../lib/views'
import { useResolvers } from '../../stores/resolvers'
import FieldGroup from '../common/FieldGroup.vue'
import SettingField from '../settings/SettingField.vue'
import PluginBlocks from '../views/PluginBlocks.vue'

// A link in New as its resolver sees it: what it is, such as a video's picture, title and length, and the resolver's view of
// it below, such as what to choose of it, its fields a line of chips; that it's being looked at, or why it couldn't be. Where
// several resolvers take it, another can be chosen for it alone (choices, with the one it goes to now, resolver). One that may
// be a web page none knows says so, with the resolver that can look for videos on it (offer), and one that
// can't be read without an account has the sign-in to it beside why. What most leave as it is, such as a video's file name,
// is behind More options, laid out as a dialog's fields, with what each does. What holds several things, each with a link of
// its own, such as a playlist, says whether it's added as one transfer or one for each
const props = defineProps<{ state: InspectedLinkState; offer: string | null; signingIn: boolean; choices: string[]; resolver: string | null }>()
const emit = defineEmits<{ look: []; ask: [resolver: string | null]; signIn: [service: string] }>()
const resolvers = useResolvers()
const { t } = useI18n()
provideFieldLayout('chips')

const view = computed(() => props.state.view)
const pluginId = computed(() => (props.state.resolver ? resolvers.wordsOf(props.state.resolver) : null))
const now = computed(() => props.state.asked ?? props.state.resolver ?? props.resolver)
// One it doesn't know, tried on it once the user said so
const tried = computed(() => props.state.asked !== null && !props.choices.includes(props.state.asked))
const items = computed(() => props.choices.map((name) => ({ label: resolvers.titleOf(name), value: name })))
const image = computed(() => (view.value?.image && view.value.imageType ? `data:${view.value.imageType};base64,${String(view.value.image)}` : null))
const facts = computed(() => factsLine(view.value?.facts, pluginId.value))
const separable = computed(() => separableItems(view.value))
const each = computed(() => (props.state.each ? separable.value : undefined))
const fields = computed(() => {
  const shown = shownDrafts(props.state.drafts)
  return each.value ? fieldsForEach(shown, view.value, each.value) : shown
})
const ways = computed(() => [
  { label: t('transfers.adding.asOne'), value: 'one' },
  { label: t('transfers.adding.asEach'), value: 'each' },
])
const eachHelp = computed(() => {
  const listed = each.value ? leavesOf(each.value.items).length : 0
  return each.value?.hasMore ? t('transfers.adding.asEachListed', { count: listed }) : t('transfers.adding.asEachHelp')
})
const main = computed(() => fields.value.filter((draft) => !draft.definition.advanced))
const advanced = computed(() => fields.value.filter((draft) => draft.definition.advanced))
const wide = computed(() => wideFields(advanced.value.map((draft) => draft.definition)))
const more = ref(false)

// Typed into since the resolver last looked: it looks again once the field is left, not at each key
const typed = new Set<string>()
function choose(draft: SettingDraft, value: string): void {
  if (draft.value === value) return
  draft.value = value
  // One that changes what the link is, such as the whole playlist
  if (!view.value?.refreshOn.includes(draft.definition.key)) return
  if (draft.definition.kind === 'Text' || draft.definition.kind === 'Number') typed.add(draft.definition.key)
  else emit('look')
}
function left(draft: SettingDraft): void {
  if (typed.delete(draft.definition.key)) emit('look')
}

function chooseItems(key: string, chosen: string[]): void {
  props.state.chosen[key] = chosen
  if (view.value?.refreshOn.includes(key)) emit('look')
}
</script>

<template>
  <article class="link-card" :data-link="state.link" :aria-label="view?.title ?? state.link" :aria-busy="state.looking">
    <img v-if="image" :src="image" alt="" class="link-card__image" />
    <div class="link-card__main">
      <header class="link-card__header">
        <div class="link-card__what">
          <p v-if="view?.title" class="link-card__title" dir="auto">{{ view.title }}</p>
          <p v-else class="link-card__link numeric" dir="ltr">{{ state.link }}</p>
          <p v-if="facts" class="link-card__facts">{{ facts }}</p>
          <p v-if="state.slow" class="link-card__facts link-card__looking" role="status">
            <UIcon name="i-lucide-loader-circle" class="animate-spin" aria-hidden="true" />{{ t('transfers.adding.inspecting') }}
          </p>
        </div>
        <USelect
          v-if="items.length > 1 && now && !tried"
          :model-value="now"
          :items="items"
          size="xs"
          class="link-card__resolver"
          :aria-label="t('transfers.adding.resolver')"
          data-testid="link-resolver"
          @update:model-value="(name: string) => name !== now && emit('ask', name)"
        />
        <UBadge v-else-if="state.resolver" color="neutral" variant="soft" class="link-card__resolver">{{ resolvers.titleOf(state.resolver) }}</UBadge>
      </header>
      <div v-if="state.error" class="link-card__error">
        <p role="alert">{{ state.error }}</p>
        <div class="link-card__again">
          <AppButton v-if="state.signInTo" kind="secondary" size="sm" icon="i-lucide-log-in" :ui="{ leadingIcon: 'rtl:-scale-x-100' }" :loading="signingIn" @click="emit('signIn', state.signInTo)">{{ t('accounts.signIn') }}</AppButton>
          <AppButton kind="link" class="p-0" @click="emit('look')">{{ t('common.tryAgain') }}</AppButton>
        </div>
      </div>
      <div v-if="offer" class="link-card__offer" data-testid="offer">
        <p>{{ state.nothing ? t('transfers.adding.foundNothing', { resolver: resolvers.titleOf(state.nothing.resolver), reason: state.nothing.reason }) : t('transfers.adding.mayBePage') }}</p>
        <AppButton v-if="!state.nothing" kind="link" icon="i-lucide-search" class="p-0" @click="emit('ask', offer)">{{ t('transfers.adding.lookWith', { resolver: resolvers.titleOf(offer) }) }}</AppButton>
      </div>
      <div v-else-if="tried && view" class="link-card__offer">
        <AppButton kind="link" class="p-0" @click="emit('ask', null)">{{ t('transfers.adding.pageItself') }}</AppButton>
      </div>
      <div v-if="separable" class="link-card__ways" role="group" :aria-label="t('transfers.adding.addAs')" data-testid="add-as">
        <span class="link-card__ways-label">{{ t('transfers.adding.addAs') }}</span>
        <UTabs :model-value="each ? 'each' : 'one'" :items="ways" :content="false" size="xs" color="neutral" :aria-label="t('transfers.adding.addAs')" @update:model-value="(way) => (state.each = way === 'each')" />
        <p v-if="each" class="link-card__facts" role="status">{{ eachHelp }}</p>
      </div>
      <PluginBlocks v-if="view || fields.length > 0" :blocks="blocksOf(view)" :plugin-id="pluginId" :chosen="state.chosen" @choose="chooseItems">
        <template #fields>
          <div v-if="main.length > 0" class="link-card__fields">
            <SettingField
              v-for="draft in main"
              :key="draft.definition.key"
              :model-value="draft.value"
              :draft="draft"
              :data-setting="draft.definition.key"
              @update:model-value="choose(draft, $event)"
              @blur="left(draft)"
            />
          </div>
          <div v-if="advanced.length > 0" class="link-card__more">
            <AppButton kind="link" class="self-start p-0" :icon="more ? 'i-lucide-chevron-up' : 'i-lucide-chevron-down'" :aria-expanded="more" @click="more = !more">
              {{ more ? t('transfers.adding.fewerOptions') : t('transfers.adding.moreOptions') }}
            </AppButton>
            <FieldGroup v-if="more" layout="grid" data-testid="more-options">
              <SettingField
                v-for="(draft, index) in advanced"
                :key="draft.definition.key"
                :model-value="draft.value"
                :draft="draft"
                :data-setting="draft.definition.key"
                :class="{ 'field--half': !wide[index] }"
                @update:model-value="choose(draft, $event)"
                @blur="left(draft)"
              />
            </FieldGroup>
          </div>
        </template>
      </PluginBlocks>
    </div>
  </article>
</template>

<style scoped>
.link-card {
  display: flex;
  align-items: flex-start;
  gap: var(--space-3);
  padding: var(--space-3);
  border: var(--line-thin) solid var(--color-border);
  border-radius: var(--radius-md);
}
.link-card__main {
  display: flex;
  flex: 1;
  flex-direction: column;
  gap: var(--space-3);
  min-width: 0;
}
.link-card__header {
  display: flex;
  align-items: flex-start;
  gap: var(--space-3);
}
.link-card__image {
  flex: none;
  width: var(--thumbnail-width);
  aspect-ratio: 16 / 9;
  object-fit: cover;
  border-radius: var(--radius-sm);
}
.link-card__what {
  flex: 1;
  min-width: 0;
}
.link-card__title {
  font-weight: var(--weight-medium);
  overflow-wrap: anywhere;
}
.link-card__link {
  font-size: var(--text-xs);
  overflow-wrap: anywhere;
}
.link-card__facts {
  color: var(--color-text-muted);
  font-size: var(--text-xs);
}
.link-card__looking {
  display: flex;
  align-items: center;
  gap: var(--space-1);
}
.link-card__resolver {
  flex: none;
}
.link-card__error {
  color: var(--color-danger);
  font-size: var(--text-xs);
  overflow-wrap: anywhere;
}
.link-card__again {
  display: flex;
  flex-wrap: wrap;
  align-items: center;
  gap: var(--space-1) var(--space-3);
  margin-top: var(--space-1);
}
.link-card__offer {
  display: flex;
  flex-wrap: wrap;
  gap: var(--space-1) var(--space-3);
  color: var(--color-text-muted);
  font-size: var(--text-xs);
  overflow-wrap: anywhere;
}
.link-card__ways {
  display: flex;
  flex-wrap: wrap;
  align-items: center;
  gap: var(--space-1) var(--space-3);
}
.link-card__ways-label {
  font-weight: var(--weight-medium);
  font-size: var(--text-sm);
}
.link-card__more {
  display: flex;
  flex-direction: column;
  gap: var(--space-3);
}
.link-card__fields {
  display: flex;
  flex-wrap: wrap;
  gap: var(--space-2);
}
@media (max-width: 639px) {
  .link-card {
    flex-direction: column;
  }
  .link-card__main {
    width: 100%;
  }
}
</style>
