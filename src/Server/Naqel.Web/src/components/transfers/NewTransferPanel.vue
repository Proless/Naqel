<script setup lang="ts">
import { useToast } from '@nuxt/ui/composables'
import { useMediaQuery } from '@vueuse/core'
import { computed, nextTick, ref, watch } from 'vue'
import { useI18n } from 'vue-i18n'
import { useFitting } from '../../composables/useFitting'
import { useNewDrop } from '../../composables/useNewDrop'
import { useOpenDialog } from '../../composables/useOpenDialogs'
import { useSignIn } from '../../composables/useSignIn'
import { placeOf } from '../../lib/destinations'
import { locationTitle } from '../../lib/locations'
import { bytes } from '../../lib/format'
import { useLocations } from '../../stores/locations'
import { useNewTransfer } from '../../stores/new-transfer'
import { useResolvers } from '../../stores/resolvers'
import PageSheet from '../common/PageSheet.vue'
import NewFilesMenu from './NewFilesMenu.vue'
import NewItemRow from './NewItemRow.vue'
import NewLinkRow from './NewLinkRow.vue'
import NewOptions from './NewOptions.vue'
import NewPluginOffer from './NewPluginOffer.vue'

// New, open: what's to be transferred, links and files together, beside where it all goes and how, and at its foot how much
// it is and the button that adds it, which stays in sight. Whether each is a download, an upload or a copy follows from where
// it's from and where it goes, and files of a location can be moved instead of copied
const draft = useNewTransfer()
const locations = useLocations()
const resolvers = useResolvers()
const toast = useToast()
const { t } = useI18n()
const { over, onPaste, dropTarget } = useNewDrop()
// The notices keep off it, as off a dialog
useOpenDialog(() => true)

// Whatever starts it, or adds to it, brings it into view, ready to type in, but for a phone's keyboard where there's something
// in it already
const narrow = useMediaQuery('(max-width: 639px)')
const form = ref<HTMLFormElement | null>(null)
const field = ref<{ inputRef: HTMLInputElement | null } | null>(null)
const hint = useFitting(() => field.value?.inputRef, () => [t('transfers.adding.paste'), t('transfers.adding.pasteOnly')])
watch(() => draft.started, async () => {
  await nextTick()
  // Not within the key press that opened it, which would be typed
  requestAnimationFrame(() => {
    const top = form.value?.getBoundingClientRect().top ?? 0
    if (top < 0 || top > window.innerHeight / 2) form.value?.scrollIntoView({ block: 'start' })
    if (!narrow.value || draft.items.length === 0) field.value?.inputRef?.focus({ preventScroll: true })
  })
}, { immediate: true })

// Enter adds the link typed, and with none typed the transfers, as in any other field
function enter(event: KeyboardEvent): void {
  if (event.isComposing || !draft.text.trim()) return
  event.preventDefault()
  draft.take()
}

// Thousands can be pasted at once
const FIRST = 50
const all = ref(false)
const shown = computed(() => (all.value ? draft.items : draft.items.slice(0, FIRST)))

// One that needs an account is signed in to from its row; every one that waited for that account is looked at again
const { signingIn, signIn } = useSignIn()
async function signInFor(link: string, service: string): Promise<void> {
  if (!(await signIn(service, link))) return
  draft.items.filter((item) => draft.stateOf(item.reference)?.signInTo === service).forEach((item) => draft.look(item.reference))
}

// How much it is, where that's known of all of it, and what that leaves where it goes
const total = computed(() => (draft.size === null ? t('transfers.adding.total', { count: draft.count }) : t('transfers.adding.totalSize', { count: draft.count, size: bytes(draft.size) })))
const room = computed(() => {
  if (draft.tooLargeForWorkFolder) {
    const { name, needed, most } = draft.tooLargeForWorkFolder
    return { fits: false, text: t('transfers.adding.workFolderTooSmall', { name, needed: bytes(needed), most: bytes(most) }) }
  }
  const location = placeOf(draft.to)?.name
  const available = location ? locations.details[location]?.available : null
  if (!location || draft.size === null || available == null) return null
  return draft.size <= available
    ? { fits: true, text: t('transfers.adding.remains', { free: bytes(available - draft.size), location: locationTitle(location) }) }
    : { fits: false, text: t('transfers.adding.tooLarge', { size: bytes(draft.size - available), location: locationTitle(location) }) }
})

async function add(): Promise<void> {
  const added = await draft.add()
  if (added > 0) toast.add({ color: 'success', icon: 'i-lucide-circle-check', title: t('transfers.adding.addedTransfers', { count: added }) })
}
</script>

<template>
  <form ref="form" class="new" :class="{ 'new--over': over }" novalidate data-testid="new" v-on="dropTarget" @submit.prevent="add">
    <PageSheet :title="t('transfers.new')" tone="accent" class="new__sheet">
      <template #actions>
        <AppButton kind="quiet" square icon="i-lucide-x" :aria-label="t('common.close')" @click="draft.close" />
      </template>
      <div class="new__body">
        <div class="new__from">
          <UFormField :label="t('transfers.adding.from')">
            <div class="new__field">
              <UInput ref="field" v-model="draft.text" dir="auto" autocomplete="off" spellcheck="false" :placeholder="hint" class="new__input" @paste="onPaste" @keydown.enter="enter" />
              <NewFilesMenu />
            </div>
          </UFormField>
          <ul v-if="draft.items.length > 0" :aria-label="t('transfers.adding.items')">
            <template v-for="item in shown" :key="item.reference">
              <NewItemRow v-if="item.file" :item="item">
                <AppButton v-if="item.opener" kind="accent-link" class="self-start p-0" @click="draft.switchOpening(item)">{{ t('transfers.adding.openWith', { resolver: resolvers.titleOf(item.opener) }) }}</AppButton>
              </NewItemRow>
              <NewLinkRow v-else :item="item" :signing-in="signingIn" @sign-in="signInFor(item.reference, $event)" />
            </template>
          </ul>
          <p v-else class="new__nothing"><UIcon name="i-lucide-files" class="new__nothing-icon" aria-hidden="true" />{{ t('transfers.adding.nothingYet') }}</p>
          <AppButton v-if="shown.length < draft.items.length" kind="accent-link" class="self-start p-0" @click="all = true">{{ t('transfers.group.showAll', { count: draft.items.length }) }}</AppButton>
          <NewPluginOffer
            v-if="draft.missing"
            :query="draft.missing.scheme"
            :label="t('transfers.adding.findPlugin', { scheme: draft.missing.scheme })"
            :description="t(draft.missing.upload ? 'transfers.adding.unhandledUpload' : 'transfers.adding.unhandledLinks', { scheme: draft.missing.scheme })"
          />
        </div>
        <div class="new__to">
          <NewOptions />
        </div>
      </div>
      <footer class="new__foot">
        <p v-if="draft.problem" class="new__problem" role="alert">{{ draft.problem }}</p>
        <p v-if="draft.count > 0" class="new__total" data-testid="new-total">
          <strong>{{ total }}</strong>
          <span v-if="room" :class="{ 'new__too-large': !room.fits }">{{ room.text }}</span>
        </p>
        <p v-if="draft.fromDevice" class="new__note">{{ t('transfers.adding.keepOpen') }}</p>
        <div class="new__actions">
          <AppButton kind="secondary" @click="draft.close">{{ t('common.cancel') }}</AppButton>
          <AppButton type="submit" :loading="draft.adding">{{ t('transfers.adding.addTransfers', { count: Math.max(1, draft.count) }) }}</AppButton>
        </div>
      </footer>
    </PageSheet>
  </form>
</template>

<style scoped>
.new {
  margin-bottom: var(--space-4);
  scroll-margin-top: var(--space-5);
}
.new__sheet.sheet {
  --sheet-border: var(--color-accent);

  box-shadow: 0 0 0 var(--ring-width) var(--color-accent-soft), var(--shadow-lg);
}
.new--over .new__sheet.sheet {
  border-style: dashed;
}
.new__body {
  display: grid;
  grid-template-columns: minmax(0, 1fr) var(--new-options-width);
}
.new__from,
.new__to {
  min-width: 0;
  padding: var(--space-4);
}
.new__from {
  display: flex;
  flex-direction: column;
  gap: var(--space-4);
}
.new__to {
  border-inline-start: var(--line-thin) solid var(--color-border);
  background: var(--color-surface-strip);
}
.new__field {
  display: flex;
  gap: var(--space-2);
}
.new__input {
  flex: 1;
  min-width: 0;
}
.new__nothing {
  display: flex;
  flex: 1;
  flex-direction: column;
  align-items: center;
  justify-content: center;
  gap: var(--space-2);
  min-height: var(--new-empty-height);
  padding: var(--space-4);
  border: var(--line-thin) dashed var(--color-border-strong);
  border-radius: var(--radius-md);
  color: var(--color-text-muted);
  text-align: center;
}
.new__nothing-icon {
  color: var(--color-accent-strong);
  font-size: var(--text-xl);
}
/* The button that adds it stays in sight, however much there is */
.new__foot {
  position: sticky;
  inset-block-end: 0;
  z-index: var(--z-sticky);
  display: flex;
  flex-wrap: wrap;
  align-items: center;
  justify-content: flex-end;
  gap: var(--space-2) var(--space-4);
  padding: var(--space-3) var(--space-4);
  border-top: var(--line-thin) solid var(--color-border);
  background: var(--color-surface-strip);
}
.new__problem {
  flex-basis: 100%;
  color: var(--color-danger);
  font-size: var(--text-sm);
  overflow-wrap: anywhere;
}
.new__total {
  display: flex;
  flex: 1;
  flex-wrap: wrap;
  gap: 0 var(--space-3);
  color: var(--color-text-muted);
}
.new__note {
  color: var(--color-text-muted);
  font-size: var(--text-sm);
}
.new__total > strong {
  color: var(--color-text);
  font-weight: var(--weight-semibold);
}
.new__total > .new__too-large {
  color: var(--color-danger);
}
.new__actions {
  display: flex;
  flex: none;
  gap: var(--space-2);
}
@container sheet (max-width: 719px) {
  .new__body {
    grid-template-columns: minmax(0, 1fr);
  }
  .new__to {
    border-block-start: var(--line-thin) solid var(--color-border);
    border-inline-start: 0;
  }
}
@media (max-width: 1023px) {
  .new__foot {
    inset-block-end: calc(var(--bar-height) + env(safe-area-inset-bottom));
  }
}
/* As wide as the screen, both buttons on one line of their own */
@container sheet (max-width: 479px) {
  .new__total {
    flex-basis: 100%;
  }
  .new__actions {
    width: 100%;
  }
  .new__actions > :last-child {
    flex: 1;
    justify-content: center;
  }
}
</style>
