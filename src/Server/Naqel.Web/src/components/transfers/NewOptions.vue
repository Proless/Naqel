<script setup lang="ts">
import { computed, ref } from 'vue'
import { useI18n } from 'vue-i18n'
import { writeModes } from '../../lib/transfers'
import { RULES, UPLOAD_LINK, useNewTransfer } from '../../stores/new-transfer'
import { useResolvers } from '../../stores/resolvers'
import LabelField from '../common/LabelField.vue'
import DestinationFolder from '../locations/DestinationFolder.vue'
import NewDestination from './NewDestination.vue'

// Where everything in New goes and how: the location and the folder in it, or the link to upload to, what's done with a file
// that's there, the labels, and behind More options which resolver gets the links
const draft = useNewTransfer()
const resolvers = useResolvers()
const { t } = useI18n()
// Not written in the template, whose type check stumbles over its slashes
const exampleLink = 'https://dav.example.com/files/'

const toHelp = computed(() => {
  if (draft.to === RULES) return t('transfers.adding.useRulesHelp')
  if (!draft.inOrder) return undefined
  const resolver = resolvers.titleOf(draft.inOrder)
  return draft.to === UPLOAD_LINK ? t('transfers.adding.inOrderToLink', { resolver }) : t('transfers.adding.inOrder', { resolver })
})
// Files of a location are copied, or moved
const ways = computed(() => [{ label: t('transfers.adding.copy'), value: 'copy' }, { label: t('transfers.adding.move'), value: 'move' }])
const writeModeHelp = computed(() => writeModes.find((mode) => mode.value === draft.writeMode)?.description)

// Which resolver gets the links: each link the first that takes it, or one of those that take one of them, for all
const AUTOMATIC = '__automatic__'
const more = ref(draft.resolver !== undefined)
const resolver = computed({
  get: () => draft.resolver ?? AUTOMATIC,
  set: (name: string) => (draft.resolver = name === AUTOMATIC ? undefined : name),
})
const resolverChoices = computed(() => [{ label: t('transfers.adding.automatic'), value: AUTOMATIC }, ...draft.resolverNames.map((name) => ({ label: resolvers.titleOf(name), value: name }))])
const resolverHelp = computed(() => {
  if (!draft.resolver) return t('transfers.adding.automaticHelp')
  return resolvers.all.find((each) => each.name === draft.resolver)?.acceptsAnyLink ? t('transfers.adding.resolverHelp') : t('transfers.adding.resolverOwnLinks')
})
</script>

<template>
  <div class="options">
    <UFormField :label="t('transfers.adding.to')" :help="toHelp" data-testid="new-to-field">
      <NewDestination />
    </UFormField>
    <DestinationFolder v-model="draft.to" />
    <UFormField v-if="draft.to === UPLOAD_LINK" :label="t('transfers.adding.link')" :help="t('transfers.adding.linkHelp')">
      <UInput v-model="draft.uploadTo" dir="ltr" autocomplete="off" :placeholder="exampleLink" class="w-full" />
    </UFormField>
    <UFormField v-if="draft.canMove" :label="t('transfers.adding.locationFiles')" :help="draft.move ? t('transfers.adding.moveHelp') : undefined" data-testid="copy-or-move">
      <UTabs :model-value="draft.move ? 'move' : 'copy'" :items="ways" :content="false" size="sm" color="neutral" class="w-full" :aria-label="t('transfers.adding.locationFiles')" @update:model-value="(way) => (draft.move = way === 'move')" />
    </UFormField>
    <UFormField :label="t('transfers.adding.whenThere')" :help="writeModeHelp">
      <USelect v-model="draft.writeMode" :items="writeModes" class="w-full" data-testid="write-mode" />
    </UFormField>
    <UFormField :label="t('transfers.details.labels')">
      <LabelField v-model="draft.labels" />
    </UFormField>
    <template v-if="resolvers.all.length > 1">
      <AppButton kind="accent-link" class="self-start p-0" :icon="more ? 'i-lucide-chevron-up' : 'i-lucide-chevron-down'" :aria-expanded="more" data-testid="new-more" @click="more = !more">
        {{ more ? t('transfers.adding.fewerOptions') : t('transfers.adding.moreOptions') }}
      </AppButton>
      <UFormField v-if="more" :label="t('transfers.adding.resolver')" :help="resolverHelp">
        <USelect v-model="resolver" :items="resolverChoices" class="w-full" data-testid="resolver" />
      </UFormField>
    </template>
  </div>
</template>

<style scoped>
.options {
  display: flex;
  flex-direction: column;
  gap: var(--space-4);
}
</style>
