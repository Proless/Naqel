<script setup lang="ts">
import type { DropdownMenuItem } from '@nuxt/ui'
import { useToast } from '@nuxt/ui/composables'
import { useDebounceFn } from '@vueuse/core'
import { computed, onMounted, reactive, ref, watch } from 'vue'
import { useI18n } from 'vue-i18n'
import { useRoute, useRouter } from 'vue-router'
import ConfirmDialog from '../components/common/ConfirmDialog.vue'
import ItemList from '../components/common/ItemList.vue'
import PageHeader from '../components/layout/PageHeader.vue'
import FolderDialog from '../components/locations/FolderDialog.vue'
import FolderTrail from '../components/locations/FolderTrail.vue'
import NameDialog from '../components/locations/NameDialog.vue'
import { cleanFolder } from '../lib/destinations'
import { folderOf, iconOf, pathIn, seedingAmong, transfersInto, usingAmong, whyNotInto } from '../lib/files'
import { absoluteTime, bytes, jobName, relativeTime } from '../lib/format'
import { locationTitle, summaryOf, type LocationInfo, type LocationItem, type TrashedItem } from '../lib/locations'
import { messageOf } from '../lib/errors'
import { useLocations } from '../stores/locations'
import { useServer } from '../stores/server'
import { useTransfers } from '../stores/transfers'

// What's in a location, a folder at a time, the folder in the address (?path=), to tidy up: new folders, and files and
// folders renamed, copied, moved and deleted, one or several at once, also to other locations, as transfers, and saved on the user's device by the browser; and its trash (…/trash),
// where what's deleted waits to be restored or deleted for good. Naqel keeps its transfers in step, and refuses what one not yet completed uses, saying
// which. Only what the location's storage can do is offered.
const route = useRoute()
const router = useRouter()
const locations = useLocations()
const transfers = useTransfers()
const server = useServer()
const toast = useToast()
const { t } = useI18n()

const name = computed(() => String(route.params.name))
const path = computed(() => (typeof route.query.path === 'string' ? cleanFolder(route.query.path) : ''))
const inTrash = computed(() => route.params.trash === 'trash')
const location = computed(() => locations.all.find((each) => each.name === name.value))
const abilities = computed<Partial<LocationInfo['abilities']>>(() => location.value?.abilities ?? {})
// What's deleted moves to the trash first, and is deleted from there
const canTrash = computed(() => abilities.value.move && abilities.value.delete)
const open = (folder: string) => void router.push({ params: { name: name.value, trash: '' }, query: folder ? { path: folder } : {} })

const items = ref<LocationItem[] | null>(null)
const trash = ref<TrashedItem[] | null>(null)
const problem = ref<string | null>(null)

// Only the last folder asked for shows, however long each takes; one asked for again stays as it is until then
let asked = 0
async function load(): Promise<void> {
  const asking = ++asked
  problem.value = null
  try {
    if (inTrash.value) {
      const found = await locations.listTrash(name.value)
      if (asking === asked) trash.value = found
    } else {
      const found = await locations.browse(name.value, path.value)
      if (asking === asked) items.value = found
    }
  } catch (error) {
    if (asking !== asked) return
    problem.value = messageOf(error)
    items.value = trash.value = null
  }
}
onMounted(() => void locations.load().catch(() => undefined))
// What transfers saved here or moved away shows once they ended, however many did at once
const reload = useDebounceFn(load, 300)
watch(() => locations.changes[name.value], (count, before) => count !== before && void reload())

// Several at once: the folder's, until another opens
const selected = reactive(new Set<string>())
const chosen = computed(() => (items.value ?? []).filter((item) => selected.has(item.path)))
const select = (item: LocationItem, on: boolean) => (on ? selected.add(item.path) : selected.delete(item.path))
const all = computed({
  get: () => (chosen.value.length === 0 ? false : chosen.value.length === items.value?.length ? true : 'indeterminate'),
  set: (on: boolean | 'indeterminate') => items.value?.forEach((item) => select(item, on === true)),
})

// Another folder, location or the trash starts anew
watch([name, path, inTrash], () => {
  items.value = trash.value = null
  selected.clear()
  void load()
}, { immediate: true })

/** Does something with each, one after another; says what failed, and then shows the folder as it is. */
async function each<T extends { name: string }, R>(them: readonly T[], act: (item: T) => Promise<R>): Promise<R[]> {
  const done: R[] = []
  for (const item of them) {
    try {
      done.push(await act(item))
    } catch (error) {
      toast.add({ color: 'error', icon: 'i-lucide-circle-x', title: t('files.failed', { name: item.name }), description: messageOf(error) })
    }
  }
  selected.clear()
  await load()
  return done
}

const naming = ref(false)
const renaming = ref<LocationItem | null>(null)
const renameOpen = ref(false)
async function create(folder: string): Promise<void> {
  await locations.createFolder(name.value, pathIn(path.value, folder))
  await load()
}
async function rename(to: string): Promise<void> {
  const item = renaming.value!
  await locations.move(name.value, item.path, pathIn(folderOf(item.path), to))
  selected.clear()
  await load()
}

// Copied or moved to a folder found in a dialog, of this location or another
const sending = ref<{ items: LocationItem[]; move: boolean }>({ items: [], move: false })
const sendOpen = ref(false)
const canMove = computed(() => abilities.value.move || abilities.value.delete)
function askSend(items: LocationItem[], move: boolean): void {
  sending.value = { items, move }
  sendOpen.value = true
}
const sendTitle = computed(() => {
  const { items, move } = sending.value
  const what = { count: items.length, name: items[0]?.name }
  return move ? t('files.moveTitle', what) : t('files.copyTitle', what)
})
// What a transfer not yet completed uses can't be moved anywhere, which is said as long as that's so
const usedBy = computed(() => (sendOpen.value && sending.value.move ? usingAmong(transfers.all, name.value, sending.value.items) : null))
const whyNot = (folder: string, to: string) =>
  whyNotInto(sending.value.items, name.value, { location: to, folder }, sending.value.move) ?? (usedBy.value && t('files.inUse', { transfer: jobName(usedBy.value) }))
// A torrent goes on seeding from another location only where that can read a file from its middle, which not every server can
function seedingNote(to: string): string | null {
  const target = locations.all.find((each) => each.name === to)
  if (!sendOpen.value || !sending.value.move || to === name.value || !target || target.abilities.randomAccess) return null
  const job = seedingAmong(transfers.all, name.value, sending.value.items)
  return job && t('files.stopsSeeding', { name: jobName(job), location: target.title })
}
async function send(folder: string, to: string): Promise<void> {
  const { items: them, move } = sending.value
  // Within the location, it's moved at once
  if (move && to === name.value && abilities.value.move) return moveWithin(them, folder)
  const failed = (item: { name: string }, why: string) =>
    toast.add({ color: 'error', icon: 'i-lucide-circle-x', title: move ? t('files.notMoved', { name: item.name }) : t('files.notCopied', { name: item.name }), description: why })
  try {
    const results = await transfers.addAll(transfersInto(them, name.value, { location: to, folder }, move, items.value ?? []))
    results.forEach(({ error }, i) => error && failed(them[i]!, error))
    const added = them.filter((_, i) => !results[i]!.error)
    selected.clear()
    if (added.length === 0) return
    const what = { count: added.length, name: added[0]!.name }
    toast.add({
      color: 'success',
      icon: move ? 'i-lucide-folder-input' : 'i-lucide-copy',
      title: move ? t('files.moving', what) : t('files.copying', what),
      actions: [{ label: t('files.showTransfers'), color: 'neutral', variant: 'outline', onClick: () => void router.push('/transfers') }],
    })
  } catch (error) {
    failed(them[0]!, messageOf(error))
  }
}
async function moveWithin(them: LocationItem[], folder: string): Promise<void> {
  const moved = await each(them, (item) => locations.move(name.value, item.path, pathIn(folder, item.name)))
  if (moved.length > 0) toast.add({ color: 'success', icon: 'i-lucide-folder-input', title: t('files.moved', { count: moved.length, name: moved[0]!.name }) })
}

// The desktop app's own window has no downloads, nor needs any for files its computer reaches itself
const canSave = computed(() => !server.access?.desktop)
async function saveToDevice(item: LocationItem): Promise<void> {
  try {
    await locations.saveToDevice(name.value, item.path)
  } catch (error) {
    toast.add({ color: 'error', icon: 'i-lucide-circle-x', title: t('files.notSaved', { name: item.name }), description: messageOf(error) })
  }
}

// Into the trash, from which it can come back, so nothing's asked first
async function remove(them: LocationItem[]): Promise<void> {
  const trashed = await each(them, (item) => locations.trash(name.value, item.path))
  if (trashed.length === 0) return
  const from = name.value
  toast.add({
    color: 'success',
    icon: 'i-lucide-trash-2',
    title: t('files.trashed', { count: trashed.length, name: trashed[0]!.name }),
    actions: [{ label: t('files.undo'), color: 'neutral', variant: 'outline', onClick: () => void each([...trashed].reverse(), (item) => locations.restore(from, item.id)) }],
  })
}

const restore = (item: TrashedItem) =>
  each([item], () => locations.restore(name.value, item.id)).then((back) => {
    if (back.length > 0) toast.add({ color: 'success', icon: 'i-lucide-undo-2', title: t('files.restored', { path: item.path }) })
  })
const ending = ref<TrashedItem | null>(null)
const endOpen = ref(false)
const emptyOpen = ref(false)
async function end(run: () => Promise<void>): Promise<void> {
  await run()
  await load()
}

function menu(item: LocationItem): DropdownMenuItem[] {
  return [
    ...(abilities.value.move ? [{ label: t('files.rename'), icon: 'i-lucide-pencil', onSelect: () => ((renaming.value = item), (renameOpen.value = true)) }] : []),
    { label: t('files.copy'), icon: 'i-lucide-copy', onSelect: () => askSend([item], false) },
    ...(canMove.value ? [{ label: t('files.move'), icon: 'i-lucide-folder-input', onSelect: () => askSend([item], true) }] : []),
    ...(canSave.value ? [{ label: t('files.saveToDevice'), icon: 'i-lucide-download', onSelect: () => void saveToDevice(item) }] : []),
    ...(canTrash.value ? [{ label: t('files.delete'), icon: 'i-lucide-trash-2', color: 'error' as const, onSelect: () => void remove([item]) }] : []),
  ]
}
</script>

<template>
  <div class="page">
    <PageHeader :title="locationTitle(name)" :subtitle="summaryOf(locations.details[name]) ?? undefined">
      <template v-if="inTrash">
        <AppButton kind="secondary" size="lg" icon="i-lucide-arrow-left" class="rtl:[&_[data-slot=leadingIcon]]:-scale-x-100" @click="open('')">{{ t('files.backToFiles') }}</AppButton>
        <AppButton kind="danger" size="lg" icon="i-lucide-trash-2" :disabled="!trash?.length" @click="emptyOpen = true">{{ t('files.emptyTrash') }}</AppButton>
      </template>
      <template v-else>
        <AppButton v-if="canTrash" kind="secondary" size="lg" icon="i-lucide-trash-2" @click="router.push({ params: { name, trash: 'trash' } })">{{ t('files.trash') }}</AppButton>
        <AppButton v-if="abilities.folders" size="lg" icon="i-lucide-folder-plus" :disabled="items === null" @click="naming = true">{{ t('locations.folder.new') }}</AppButton>
      </template>
    </PageHeader>

    <ItemList v-if="inTrash" :label="t('files.trash')" :loaded="trash !== null" :count="trash?.length ?? 0" :error="problem" data-testid="trash" @retry="load">
      <li v-for="item in trash" :key="item.id" class="file" :data-item="item.path">
        <UIcon :name="iconOf(item)" class="file__icon" aria-hidden="true" />
        <div class="file__text">
          <span class="file__name"><bdi>{{ item.name }}</bdi></span>
          <span class="file__about">
            <bdi>{{ item.path }}</bdi> · <span :title="absoluteTime(new Date(item.deleted))">{{ t('files.deleted', { when: relativeTime(new Date(item.deleted)) }) }}</span>
            <template v-if="item.size !== null"> · {{ bytes(item.size) }}</template>
          </span>
        </div>
        <div class="file__actions">
          <AppButton kind="secondary" size="sm" icon="i-lucide-undo-2" :aria-label="t('files.restoreOne', { name: item.name })" @click="restore(item)">{{ t('files.restore') }}</AppButton>
          <AppButton kind="danger-quiet" size="sm" icon="i-lucide-trash-2" :aria-label="t('files.endOne', { name: item.name })" @click="((ending = item), (endOpen = true))" />
        </div>
      </li>
      <template #empty>
        <UEmpty icon="i-lucide-trash-2" :title="t('files.trashEmpty')" :description="t('files.trashEmptyDescription')" variant="naked" size="lg" class="py-12" />
      </template>
    </ItemList>

    <ItemList v-else :label="t('files.in', { path: pathIn(locationTitle(name), path) })" :loaded="items !== null" :count="items?.length ?? 0" :error="problem" data-testid="files" @retry="load">
      <template #header>
        <div class="bar">
          <UCheckbox v-if="items?.length" v-model="all" :aria-label="t('files.selectAll')" />
          <FolderTrail :location="name" :path="path" @open="open" />
          <div v-if="chosen.length > 0" class="bar__chosen" role="group" :aria-label="t('files.selected', { count: chosen.length })">
            <span class="bar__count">{{ t('files.selected', { count: chosen.length }) }}</span>
            <AppButton kind="secondary" size="sm" icon="i-lucide-copy" @click="askSend(chosen, false)">{{ t('files.copy') }}</AppButton>
            <AppButton v-if="canMove" kind="secondary" size="sm" icon="i-lucide-folder-input" @click="askSend(chosen, true)">{{ t('files.move') }}</AppButton>
            <AppButton v-if="canTrash" kind="danger-quiet" size="sm" icon="i-lucide-trash-2" @click="remove(chosen)">{{ t('files.delete') }}</AppButton>
          </div>
          <AppButton v-else kind="quiet" size="sm" icon="i-lucide-refresh-cw" class="bar__refresh" :aria-label="t('files.refresh')" :title="t('files.refresh')" @click="load" />
        </div>
      </template>
      <li v-for="item in items" :key="item.path" class="file" :data-item="item.path">
        <UCheckbox :model-value="selected.has(item.path)" :aria-label="t('files.select', { name: item.name })" @update:model-value="(on) => select(item, on === true)" />
        <UIcon :name="iconOf(item)" class="file__icon" aria-hidden="true" />
        <div class="file__text file__text--columns">
          <AppButton v-if="item.isFolder" kind="link" class="file__name p-0 text-(--color-text)" @click="open(item.path)"><bdi>{{ item.name }}</bdi></AppButton>
          <span v-else class="file__name"><bdi>{{ item.name }}</bdi></span>
          <span v-if="item.size !== null || item.modified !== null" class="file__about">
            <span v-if="item.size !== null" class="file__size">{{ bytes(item.size) }}</span>
            <span v-if="item.size !== null && item.modified !== null" class="file__separator"> · </span>
            <span v-if="item.modified !== null" class="file__modified" :title="absoluteTime(new Date(item.modified))">{{ relativeTime(new Date(item.modified)) }}</span>
          </span>
        </div>
        <UDropdownMenu :items="menu(item)" :content="{ align: 'end' }">
          <AppButton kind="quiet" icon="i-lucide-ellipsis" :aria-label="t('locations.more', { name: item.name })" />
        </UDropdownMenu>
      </li>
      <template #empty>
        <UEmpty icon="i-lucide-folder-open" :title="t('files.empty')" :description="t('files.emptyDescription')" variant="naked" size="lg" class="py-12" />
      </template>
    </ItemList>

    <NameDialog v-model:open="naming" :title="t('locations.folder.new')" :action="t('files.create')" :run="create" />
    <NameDialog v-model:open="renameOpen" :title="t('files.renameTitle', { name: renaming?.name })" :action="t('files.rename')" :name="renaming?.name" :run="rename" />
    <FolderDialog
      v-model:open="sendOpen"
      among
      :location="name"
      :folder="path"
      :title="sendTitle"
      :action="sending.move ? t('files.moveHere') : t('files.copyHere')"
      :refuse="whyNot"
      :note="seedingNote"
      @choose="send"
    />
    <ConfirmDialog
      v-model:open="endOpen"
      :title="t('files.endTitle', { name: ending?.name })"
      :description="t('files.endDescription')"
      :action="t('files.end')"
      danger
      :run="() => end(() => locations.deleteTrashed(name, ending!.id))"
    />
    <ConfirmDialog v-model:open="emptyOpen" :title="t('files.emptyTrashTitle')" :description="t('files.endDescription')" :action="t('files.emptyTrash')" danger :run="() => end(() => locations.emptyTrash(name))" />
  </div>
</template>

<style scoped>
.bar {
  display: flex;
  flex-wrap: wrap;
  align-items: center;
  gap: var(--space-2) var(--space-3);
  min-height: var(--strip-height);
  padding: var(--space-2) var(--space-4);
  border-bottom: var(--line-thin) solid var(--color-border);
  background: var(--color-surface-strip);
}
.bar__chosen {
  display: flex;
  flex-wrap: wrap;
  align-items: center;
  gap: var(--space-2);
  margin-inline-start: auto;
}
.bar__count {
  color: var(--color-text-muted);
  font-size: var(--text-sm);
}
.bar__refresh {
  margin-inline-start: auto;
}
.file {
  display: flex;
  align-items: center;
  gap: var(--space-3);
  min-height: var(--row-height-sm);
  margin-inline: var(--space-4);
  padding-block: var(--space-1-5);
}
.file + .file {
  border-top: var(--line-thin) solid var(--color-divider);
}
.file__icon {
  flex: none;
  color: var(--color-text-muted);
  font-size: var(--icon-md);
}
.file__text {
  display: flex;
  flex: 1;
  flex-direction: column;
  align-items: flex-start;
  min-width: 0;
}
.file__name {
  max-width: 100%;
  overflow-wrap: anywhere;
  white-space: normal;
  text-align: start;
}
.file__about {
  color: var(--color-text-muted);
  font-size: var(--text-xs);
  overflow-wrap: anywhere;
}
.file__actions {
  display: flex;
  flex: none;
  gap: var(--space-1);
}
/* Where there's room, a file's size and when it changed are columns beside its name */
@container sheet (min-width: 640px) {
  .file__text--columns {
    flex-direction: row;
    align-items: center;
    gap: var(--space-4);
  }
  .file__text--columns .file__name {
    margin-inline-end: auto;
  }
  .file__text--columns .file__about {
    display: grid;
    flex: none;
    grid-template-columns: var(--col-size-sm) var(--col-left);
    gap: var(--space-4);
    font-size: var(--text-sm);
  }
  .file__size {
    text-align: end;
  }
  .file__modified {
    grid-column: 2;
  }
  .file__separator {
    display: none;
  }
}
</style>
