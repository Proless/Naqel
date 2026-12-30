<script setup lang="ts">
import { computed, ref } from 'vue'
import { useI18n } from 'vue-i18n'
import { factsLine } from '../../lib/facts'
import { provideFieldLayout, wideFields } from '../../lib/field-layout'
import { fieldsForEach } from '../../lib/inspections'
import type { NewItem } from '../../lib/new-transfers'
import { shownDrafts, type SettingDraft } from '../../lib/settings'
import { blocksOf, leavesOf, separableItems } from '../../lib/views'
import { useNewTransfer } from '../../stores/new-transfer'
import { useResolvers } from '../../stores/resolvers'
import FieldGroup from '../common/FieldGroup.vue'
import SettingField from '../settings/SettingField.vue'
import PluginBlocks from '../views/PluginBlocks.vue'
import NewItemRow from './NewItemRow.vue'
import NewPluginOffer from './NewPluginOffer.vue'

// A link in New as its resolver sees it: what it is, such as a video's picture, title and length, and the resolver's view of
// it below, such as what to choose of it, its fields a line of chips; that it's being looked at, or why it couldn't be. Where
// several resolvers take it, another can be chosen for it alone. One that may be a web page none knows says so, with the
// resolver that can look for videos on it, or the catalog to find a plugin that can, and one that can't be read without an account has the sign-in to it beside why.
// What most leave as it is, such as a video's file name, is behind More options, laid out as a dialog's fields, with what each
// does. What holds several things, each with a link of its own, such as a playlist, says whether it's added as one transfer or
// one for each
const props = defineProps<{ item: NewItem; signingIn: ReadonlySet<string> }>()
const emit = defineEmits<{ signIn: [service: string] }>()
const draft = useNewTransfer()
const resolvers = useResolvers()
const { t } = useI18n()
provideFieldLayout('chips')

const link = computed(() => props.item.reference)
const state = computed(() => draft.stateOf(link.value))
const view = computed(() => state.value?.view)
const pluginId = computed(() => (state.value?.resolver ? resolvers.wordsOf(state.value.resolver) : null))
const image = computed(() => (view.value?.image && view.value.imageType ? `data:${view.value.imageType};base64,${String(view.value.image)}` : null))
const facts = computed(() => factsLine(view.value?.facts, pluginId.value))
const offer = computed(() => (state.value ? draft.offerOf(state.value) : null))
// A page, with nothing installed that could look for videos on it
const pageOnly = computed(() => !offer.value && state.value !== undefined && draft.isPage(state.value))

// The resolver it goes to: chosen here where several take it, or said where it isn't Naqel's own
const takers = computed(() => draft.takersOf(link.value))
const now = computed(() => state.value?.asked ?? state.value?.resolver ?? draft.resolver ?? draft.automaticOf(link.value))
// One it doesn't know, tried on it once the user said so
const tried = computed(() => state.value?.asked != null && !takers.value.includes(state.value.asked))
const choices = computed(() => takers.value.map((name) => ({ label: resolvers.titleOf(name), value: name })))
const other = computed(() => (state.value?.resolver && resolvers.pluginOf(state.value.resolver) ? resolvers.titleOf(state.value.resolver) : null))

const separable = computed(() => separableItems(view.value))
const each = computed(() => (state.value?.each ? separable.value : undefined))
const fields = computed(() => {
  const shown = shownDrafts(state.value?.drafts ?? [])
  return each.value ? fieldsForEach(shown, view.value ?? null, each.value) : shown
})
const ways = computed(() => [
  { label: t('transfers.adding.asOne'), value: 'one' },
  { label: t('transfers.adding.asEach'), value: 'each' },
])
const eachHelp = computed(() => {
  const listed = each.value ? leavesOf(each.value.items).length : 0
  return each.value?.hasMore ? t('transfers.adding.asEachListed', { count: listed }) : t('transfers.adding.asEachHelp')
})
const main = computed(() => fields.value.filter((field) => !field.definition.advanced))
const advanced = computed(() => fields.value.filter((field) => field.definition.advanced))
const wide = computed(() => wideFields(advanced.value.map((field) => field.definition)))
const more = ref(false)
const looks = computed(() => blocksOf(view.value).length > 0 || fields.value.length > 0)

const look = () => draft.look(link.value)
// Typed into since the resolver last looked: it looks again once the field is left, not at each key
const typed = new Set<string>()
function choose(field: SettingDraft, value: string): void {
  if (field.value === value) return
  field.value = value
  // One that changes what the link is, such as the whole playlist
  if (!view.value?.refreshOn.includes(field.definition.key)) return
  if (field.definition.kind === 'Text' || field.definition.kind === 'Number') typed.add(field.definition.key)
  else look()
}
function left(field: SettingDraft): void {
  if (typed.delete(field.definition.key)) look()
}

function chooseItems(key: string, chosen: string[]): void {
  if (!state.value) return
  state.value.chosen[key] = chosen
  if (view.value?.refreshOn.includes(key)) look()
}
</script>

<template>
  <NewItemRow :item="item" :title="view?.title ?? undefined" :image="image" :facts="facts" :busy="state?.looking">
    <template #about>
      <span v-if="choices.length > 1 && now && !tried">
        <USelect
          :model-value="now"
          :items="choices"
          size="xs"
          variant="soft"
          :aria-label="t('transfers.adding.resolver')"
          :ui="{ content: 'min-w-fit' }"
          data-testid="link-resolver"
          @update:model-value="(name) => name !== now && draft.ask(link, String(name))"
        />
      </span>
      <span v-else-if="other">{{ other }}</span>
      <span v-if="state?.slow" role="status"><UIcon name="i-lucide-loader-circle" class="link__looking animate-spin" aria-hidden="true" />{{ t('transfers.adding.analyzing') }}</span>
    </template>
    <template v-if="item.device || (state && (state.error || offer || pageOnly || (tried && view) || separable || looks))" #default>
      <AppButton v-if="item.device" kind="accent-link" class="self-start p-0" @click="draft.switchOpening(item)">{{ t('transfers.adding.transferItself') }}</AppButton>
      <template v-if="state">
        <div v-if="state.error" class="link__error">
          <p role="alert">{{ state.error }}</p>
          <AppButton v-if="state.signInTo" kind="secondary" size="sm" icon="i-lucide-log-in" :ui="{ leadingIcon: 'rtl:-scale-x-100' }" :loading="signingIn.has(state.signInTo)" @click="emit('signIn', state.signInTo)">{{ t('accounts.signIn') }}</AppButton>
          <AppButton kind="link" class="p-0" @click="look">{{ t('common.tryAgain') }}</AppButton>
        </div>
        <div v-if="offer" class="link__offer" data-testid="offer">
          <p>{{ state.nothing ? t('transfers.adding.noResults', { resolver: resolvers.titleOf(state.nothing.resolver), reason: state.nothing.reason }) : t('transfers.adding.mayBePage') }}</p>
          <AppButton v-if="!state.nothing" kind="accent-link" icon="i-lucide-search" class="p-0" @click="draft.ask(link, offer)">{{ t('transfers.adding.lookWith', { resolver: resolvers.titleOf(offer) }) }}</AppButton>
        </div>
        <div v-else-if="pageOnly" class="link__offer" data-testid="page-only">
          <p>{{ t('transfers.adding.mayBePage') }}</p>
          <NewPluginOffer link query="video" :label="t('transfers.adding.findVideoPlugin')" :description="t('transfers.adding.videoPlugins')" />
        </div>
        <div v-else-if="tried && view" class="link__offer">
          <AppButton kind="accent-link" class="p-0" @click="draft.ask(link, null)">{{ t('transfers.adding.pageItself') }}</AppButton>
        </div>
        <div v-if="separable" class="link__ways" role="group" :aria-label="t('transfers.adding.addAs')" data-testid="add-as">
          <span class="link__ways-label">{{ t('transfers.adding.addAs') }}</span>
          <UTabs :model-value="each ? 'each' : 'one'" :items="ways" :content="false" size="xs" color="neutral" :aria-label="t('transfers.adding.addAs')" @update:model-value="(way) => (state!.each = way === 'each')" />
          <p v-if="each" class="link__help" role="status">{{ eachHelp }}</p>
        </div>
        <PluginBlocks v-if="looks" :blocks="blocksOf(view)" :plugin-id="pluginId" :chosen="state.chosen" @choose="chooseItems">
          <template #fields>
            <div v-if="main.length > 0" class="link__fields">
              <SettingField
                v-for="field in main"
                :key="field.definition.key"
                :model-value="field.value"
                :draft="field"
                :data-setting="field.definition.key"
                @update:model-value="choose(field, $event)"
                @blur="left(field)"
              />
            </div>
            <div v-if="advanced.length > 0" class="link__more">
              <AppButton kind="accent-link" class="self-start p-0" :icon="more ? 'i-lucide-chevron-up' : 'i-lucide-chevron-down'" :aria-expanded="more" @click="more = !more">
                {{ more ? t('transfers.adding.fewerOptions') : t('transfers.adding.moreOptions') }}
              </AppButton>
              <FieldGroup v-if="more" layout="grid" data-testid="more-options">
                <SettingField
                  v-for="(field, index) in advanced"
                  :key="field.definition.key"
                  :model-value="field.value"
                  :draft="field"
                  :data-setting="field.definition.key"
                  :class="{ 'field--half': !wide[index] }"
                  @update:model-value="choose(field, $event)"
                  @blur="left(field)"
                />
              </FieldGroup>
            </div>
          </template>
        </PluginBlocks>
      </template>
    </template>
  </NewItemRow>
</template>

<style scoped>
.link__looking {
  margin-inline-end: var(--space-1);
}
.link__error,
.link__offer {
  display: flex;
  flex-wrap: wrap;
  align-items: center;
  gap: var(--space-1) var(--space-3);
  font-size: var(--text-sm);
  overflow-wrap: anywhere;
}
.link__error {
  color: var(--color-danger);
}
.link__offer,
.link__help {
  color: var(--color-text-muted);
}
.link__help {
  font-size: var(--text-xs);
}
.link__ways {
  display: flex;
  flex-wrap: wrap;
  align-items: center;
  gap: var(--space-1) var(--space-3);
}
.link__ways-label {
  font-weight: var(--weight-medium);
  font-size: var(--text-sm);
}
.link__more {
  display: flex;
  flex-direction: column;
  gap: var(--space-3);
}
.link__fields {
  display: flex;
  flex-wrap: wrap;
  gap: var(--space-2);
}
</style>
