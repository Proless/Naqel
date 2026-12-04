<script setup lang="ts">
import { useToast } from '@nuxt/ui/composables'
import { computed, ref, watch } from 'vue'
import { parseLinks } from '../../lib/actions'
import { useDesktop } from '../../stores/desktop'
import { useDownloads } from '../../stores/downloads'
import { useLocations } from '../../stores/locations'
import { useServer } from '../../stores/server'

// Adds one or more downloads: links pasted, typed or dropped, one per line, to a storage location, or in the desktop
// app, to a folder of the computer picked through it
const open = defineModel<boolean>('open', { default: false })
const props = defineProps<{ links?: string }>()
const downloads = useDownloads()
const locations = useLocations()
const server = useServer()
const desktop = useDesktop()
const toast = useToast()

const text = ref('')
const destination = ref<string | undefined>()
const adding = ref(false)
const problems = ref<{ link: string; error: string }[]>([])
const problem = ref<string | null>(null)

// Folders picked while the dialog is open stay among the choices
const PICK = '__pick__'
const folders = ref<{ label: string; value: string }[]>([])
const choices = computed(() => [
  ...locations.all.filter((location) => location.available).map((location) => ({ label: `${location.name} · ${location.uri}`, value: location.uri })),
  ...folders.value,
  ...(desktop.available ? [{ label: 'A folder on this computer…', value: PICK, icon: 'i-lucide-folder-search' }] : []),
])
const picked = computed({
  get: () => destination.value,
  set: (value: string | undefined) => {
    if (value === PICK) void pickFolder()
    else destination.value = value
  },
})
async function pickFolder(): Promise<void> {
  const folder = await desktop.pickFolder('Save the downloads to').catch(() => null)
  if (!folder) return
  if (!folders.value.some((each) => each.value === folder.uri)) folders.value = [...folders.value, { label: folder.path, value: folder.uri }]
  destination.value = folder.uri
}
const parsed = computed(() => parseLinks(text.value))

// Also when it's open from the start, as when links handed over open the downloads with it
watch([open, () => props.links], async ([isOpen, links], [wasOpen] = [false, undefined]) => {
  if (!isOpen) return
  // Links handed over while it's open join those there
  if (wasOpen) {
    if (links) text.value = [text.value.trim(), links].filter(Boolean).join('\n')
    return
  }
  text.value = links ?? ''
  problems.value = []
  problem.value = null
  await locations.load().catch(() => undefined)
  destination.value = server.defaultDestination ?? choices.value.find((choice) => choice.value !== PICK)?.value
}, { immediate: true })

function onDrop(event: DragEvent): void {
  const dropped = event.dataTransfer?.getData('text/uri-list') || event.dataTransfer?.getData('text/plain') || ''
  if (dropped) {
    text.value = [text.value.trim(), dropped.trim()].filter(Boolean).join('\n')
  }
}

async function add(): Promise<void> {
  problem.value = null
  if (parsed.value.links.length === 0) {
    problem.value = parsed.value.invalid.length > 0 ? `"${parsed.value.invalid[0]}" isn't a link.` : 'Paste or type at least one link.'
    return
  }
  if (!destination.value) {
    problem.value = desktop.available ? 'Choose where they go.' : 'Choose where they go. The server saves only to its storage locations.'
    return
  }
  adding.value = true
  try {
    const results = await downloads.add(parsed.value.links, destination.value)
    const added = results.filter((result) => !result.error).length
    problems.value = results.filter((result): result is { link: string; error: string } => !!result.error)
    if (added > 0) {
      toast.add({ color: 'success', icon: 'i-lucide-circle-check', title: added === 1 ? 'Added a download' : `Added ${added} downloads` })
    }
    if (problems.value.length === 0) {
      open.value = false
    } else {
      // What couldn't be added stays, to change or try again
      text.value = problems.value.map((failed) => failed.link).join('\n')
    }
  } finally {
    adding.value = false
  }
}
</script>

<template>
  <UModal v-model:open="open" title="New download" description="Paste or drop links, one per line." :ui="{ content: 'sm:max-w-xl' }">
    <template #body>
      <form id="add-download" class="form" novalidate @submit.prevent="add">
        <UFormField label="Links" :help="`${parsed.links.length} ${parsed.links.length === 1 ? 'link' : 'links'}`">
          <UTextarea
            v-model="text"
            :rows="4"
            autoresize
            :maxrows="10"
            placeholder="https://example.com/file.iso"
            class="w-full"
            :ui="{ base: 'font-(family-name:--font-mono) text-xs' }"
            autofocus
            @drop.prevent="onDrop"
            @dragover.prevent
          />
        </UFormField>
        <UFormField label="Save to" :help="choices.length === 0 ? 'The server has no storage locations yet: add one in Locations.' : undefined">
          <USelect v-model="picked" :items="choices" :placeholder="desktop.available ? 'Choose a folder or a location' : 'Choose a storage location'" class="w-full" :disabled="choices.length === 0" />
        </UFormField>
        <p v-if="problem" class="form__error" role="alert">{{ problem }}</p>
        <ul v-if="problems.length" class="form__problems" role="alert">
          <li v-for="failed in problems" :key="failed.link"><span class="mono">{{ failed.link }}</span>: {{ failed.error }}</li>
        </ul>
      </form>
    </template>
    <template #footer>
      <div class="form__actions">
        <UButton color="neutral" variant="outline" @click="open = false">Cancel</UButton>
        <UButton type="submit" form="add-download" icon="i-lucide-plus" :loading="adding">
          {{ parsed.links.length > 1 ? `Add ${parsed.links.length} downloads` : 'Add download' }}
        </UButton>
      </div>
    </template>
  </UModal>
</template>

<style scoped>
.form {
  display: flex;
  flex-direction: column;
  gap: var(--space-4);
}
.form__error,
.form__problems {
  color: var(--color-danger);
}
.form__problems {
  margin: 0;
  padding-left: var(--space-4);
  font-size: var(--text-xs);
  overflow-wrap: anywhere;
}
.form__actions {
  display: flex;
  justify-content: flex-end;
  gap: var(--space-2);
  width: 100%;
}
</style>
