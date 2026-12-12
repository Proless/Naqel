<script setup lang="ts">
import { direction, ways } from '../../lib/jobs'
import { useToast } from '@nuxt/ui/composables'
import { computed, ref, watch } from 'vue'
import { NaqelError, type JobInfo } from '../../api/client'
import { canPause, canResume } from '../../lib/actions'
import { copyText } from '../../lib/clipboard'
import { absoluteTime, bytes, isDone, isRunning, jobName, percent, rate, remaining, stateText, stateTone } from '../../lib/format'
import { useTransfers } from '../../stores/transfers'
import ProgressLine from '../common/ProgressLine.vue'
import StatusMarker from '../common/StatusMarker.vue'
import { useEngines } from '../../stores/engines'
import { factValue } from '../../lib/facts'

// A transfer in full: its link, where it goes, when, why it failed, its limits and labels, and its files with their parts
const open = defineModel<boolean>('open', { default: false })
const props = defineProps<{ job: JobInfo | null }>()
const emit = defineEmits<{ remove: []; show: [jobId: string] }>()
const transfers = useTransfers()
const engines = useEngines()
const toast = useToast()

const speed = ref<number | null>(null)
const connections = ref<number | null>(null)
const labels = ref<string[]>([])
const saving = ref<'limits' | 'labels' | null>(null)

// The fields start from the job as it is when it's opened, and don't jump while being edited: only opening the panel
// or another job resets them, not the job's progress (the sources are compared one by one, not as a new array)
watch(
  [open, () => props.job?.id],
  () => {
    if (!props.job) return
    speed.value = props.job.limits.maxBytesPerSecond > 0 ? Math.round(props.job.limits.maxBytesPerSecond / 1000) : null
    connections.value = props.job.limits.maxConnections
    labels.value = [...props.job.labels]
  },
  { immediate: true },
)

const name = computed(() => (props.job ? jobName(props.job) : ''))

// The jobs it's linked to: those its finished files continued as, such as a torrent, and the one it continues
const linked = (ids: string | undefined) =>
  (ids ?? '')
    .split(',')
    .filter(Boolean)
    .map((id) => ({ id, job: transfers.get(id) }))
const continuedAs = computed(() => linked(props.job?.data.continuedAs))
const continuedFrom = computed(() => linked(props.job?.data.continuedFrom))
const share = computed(() => (props.job ? (isDone(props.job.state) ? 100 : percent(props.job.progress.transferred, props.job.progress.total)) : null))

async function save(what: 'limits' | 'labels'): Promise<void> {
  if (!props.job) return
  saving.value = what
  try {
    if (what === 'limits') {
      await transfers.setLimits(props.job.id, { maxBytesPerSecond: (speed.value ?? 0) * 1000, maxConnections: connections.value || null })
    } else {
      await transfers.setLabels(props.job.id, labels.value)
    }
    toast.add({ color: 'success', icon: 'i-lucide-circle-check', title: what === 'limits' ? 'Limits changed' : 'Labels saved' })
  } catch (error) {
    toast.add({ color: 'error', icon: 'i-lucide-circle-x', title: "That didn't work", description: error instanceof NaqelError ? error.message : String(error) })
  } finally {
    saving.value = null
  }
}

async function copy(): Promise<void> {
  if (!props.job) return
  await copyText(props.job.reference)
  toast.add({ color: 'success', icon: 'i-lucide-copy', title: 'Link copied' })
}
</script>

<template>
  <USlideover v-model:open="open" :title="name" :description="job ? stateText(job.state) : undefined" :ui="{ content: 'sm:max-w-lg' }">
    <template #body>
      <div v-if="job" class="details" data-testid="details">
        <section class="details__section">
          <div class="details__status">
            <StatusMarker :tone="stateTone(job.state)" :label="stateText(job.state)" :turning="stateTone(job.state) === 'accent'" size="sm" />
            <span class="tabular details__muted">
              {{ job.progress.total === null ? bytes(job.progress.transferred) : `${bytes(job.progress.transferred)} of ${bytes(job.progress.total)}` }}
              <template v-if="job.state === 'Transferring' && job.progress.rate > 0">
                · {{ rate(job.progress.rate) }}<template v-if="remaining(job.progress.transferred, job.progress.total, job.progress.rate)">
                  · {{ remaining(job.progress.transferred, job.progress.total, job.progress.rate) }} left</template
                ></template
              >
            </span>
          </div>
          <ProgressLine
            v-if="!isDone(job.state)"
            :value="share === null && isRunning(job.state) ? null : Math.floor(share ?? 0)"
            :state="job.state === 'Failed' ? 'failed' : isRunning(job.state) ? 'moving' : 'paused'"
            :label="name"
          />
          <UAlert v-if="job.error" color="error" variant="subtle" icon="i-lucide-circle-x" :title="job.error.message" :description="`${job.error.kind}${job.error.isTransient ? ', may pass if tried again' : ''}`" />
          <UAlert
            v-if="job.data.handOverProblem"
            color="warning"
            variant="subtle"
            icon="i-lucide-triangle-alert"
            title="It couldn't continue"
            :description="job.data.handOverProblem"
            data-testid="hand-over-problem"
          />
        </section>

        <dl class="details__facts">
          <dt>Way</dt>
          <dd>{{ ways[direction(job)].label }}</dd>
          <dt>From</dt>
          <dd class="details__link">
            <span class="numeric">{{ job.reference }}</span>
            <UButton icon="i-lucide-copy" color="neutral" variant="ghost" size="xs" aria-label="Copy link" @click="copy" />
          </dd>
          <dt>To</dt>
          <dd class="numeric">{{ job.destination }}</dd>
          <dt>Added</dt>
          <dd>{{ absoluteTime(new Date(job.added)) }}</dd>
          <template v-if="job.completed">
            <dt>Finished</dt>
            <dd>{{ absoluteTime(new Date(job.completed)) }}</dd>
          </template>
          <dt>Engine</dt>
          <dd>{{ engines.titleOf(job.engine) }}</dd>
          <!-- What its engine says about it, such as a torrent's peers and ratio (ADR-0024) -->
          <template v-for="fact in job.progress.facts" :key="fact.key">
            <dt>{{ fact.title }}</dt>
            <dd class="tabular" :data-fact="fact.key">{{ factValue(fact) }}</dd>
          </template>
          <template v-for="link in [{ title: 'Continued as', jobs: continuedAs }, { title: 'Continues', jobs: continuedFrom }]" :key="link.title">
            <template v-if="link.jobs.length > 0">
              <dt>{{ link.title }}</dt>
              <dd class="details__linked" :data-testid="link.title === 'Continued as' ? 'continued-as' : 'continues'">
                <template v-for="other in link.jobs" :key="other.id">
                  <UButton v-if="other.job" variant="link" color="primary" class="p-0" @click="emit('show', other.id)">{{ jobName(other.job) }}</UButton>
                  <span v-else class="details__gone">A transfer that's been removed</span>
                </template>
              </dd>
            </template>
          </template>
        </dl>

        <section class="details__section">
          <h3 class="details__heading">Limits</h3>
          <form class="details__limits" @submit.prevent="save('limits')">
            <UFormField label="Speed limit" help="KB/s; empty for none">
              <UInputNumber v-model="speed" :min="0" placeholder="None" class="w-full" />
            </UFormField>
            <UFormField label="Connections" help="Empty for the setting's">
              <UInputNumber v-model="connections" :min="1" :max="32" placeholder="Default" class="w-full" />
            </UFormField>
            <UButton type="submit" color="neutral" variant="outline" :loading="saving === 'limits'" class="details__apply">Apply limits</UButton>
          </form>
        </section>

        <section class="details__section">
          <h3 class="details__heading">Labels</h3>
          <!-- Not a form: Enter adds a label to the field, and only Save saves them -->
          <div class="details__row">
            <UInputTags v-model="labels" placeholder="Add a label" aria-label="Labels" class="flex-1" />
            <UButton color="neutral" variant="outline" :loading="saving === 'labels'" @click="save('labels')">Save</UButton>
          </div>
        </section>

        <section v-if="job.progress.files.length" class="details__section">
          <h3 class="details__heading">{{ job.progress.files.length === 1 ? 'File' : `${job.progress.files.length} files` }}</h3>
          <ul class="details__files">
            <li v-for="file in job.progress.files" :key="file.path + file.name" class="details__file">
              <div class="details__file-head">
                <span class="details__file-name">{{ file.path ? `${file.path}/${file.name}` : file.name }}</span>
                <span class="tabular details__muted">{{ file.length === null ? bytes(file.transferred) : `${bytes(file.transferred)} of ${bytes(file.length)}` }}</span>
              </div>
              <ProgressLine
                v-if="!file.done"
                :value="Math.floor(percent(file.transferred, file.length) ?? 0)"
                :state="job.state === 'Failed' ? 'failed' : isRunning(job.state) ? 'moving' : 'paused'"
                :label="file.name"
              />
              <ol v-if="file.parts.length > 1" class="details__parts" :aria-label="`Parts of ${file.name}`">
                <li v-for="(part, index) in file.parts" :key="part.start" class="tabular">
                  Part {{ index + 1 }}: {{ bytes(part.start) }}<template v-if="part.length !== null"> to {{ bytes(part.start + part.length) }}</template>
                  · {{ part.state }} · {{ bytes(part.transferred) }}
                </li>
              </ol>
            </li>
          </ul>
        </section>
      </div>
    </template>
    <template #footer>
      <div v-if="job" class="details__actions">
        <UButton v-if="canPause(job.state)" color="neutral" variant="outline" icon="i-lucide-pause" @click="transfers.pause(job.id)">Pause</UButton>
        <UButton v-else-if="canResume(job.state)" color="neutral" variant="outline" :icon="job.state === 'Failed' ? 'i-lucide-rotate-ccw' : 'i-lucide-play'" @click="transfers.resume(job.id)">
          {{ job.state === 'Failed' ? 'Retry' : 'Resume' }}
        </UButton>
        <UButton color="error" variant="soft" icon="i-lucide-trash-2" class="ms-auto" @click="emit('remove')">Remove</UButton>
      </div>
    </template>
  </USlideover>
</template>

<style scoped>
.details__linked {
  display: flex;
  flex-direction: column;
  align-items: flex-start;
  gap: var(--space-1);
  min-width: 0;
}
.details__gone {
  color: var(--color-text-muted);
}
.details {
  display: flex;
  flex-direction: column;
  gap: var(--space-6);
}
.details__section {
  display: flex;
  flex-direction: column;
  gap: var(--space-3);
}
.details__status {
  display: flex;
  align-items: center;
  gap: var(--space-3);
}
.details__muted {
  color: var(--color-text-muted);
  font-size: var(--text-xs);
}
.details__facts {
  display: grid;
  grid-template-columns: max-content 1fr;
  gap: var(--space-2) var(--space-4);
  margin: 0;
}
.details__facts dt {
  color: var(--color-text-muted);
}
.details__facts dd {
  margin: 0;
  min-width: 0;
  overflow-wrap: anywhere;
}
.details__link {
  display: flex;
  align-items: flex-start;
  gap: var(--space-1);
}
.details__heading {
  font-size: var(--text-sm);
  font-weight: var(--weight-semibold);
}
.details__row {
  display: flex;
  align-items: flex-start;
  gap: var(--space-3);
  flex-wrap: wrap;
}
.details__limits {
  display: grid;
  grid-template-columns: 1fr 1fr;
  gap: var(--space-3);
}
.details__apply {
  grid-column: 2;
  justify-self: end;
}
.details__files,
.details__parts {
  margin: 0;
  padding: 0;
  list-style: none;
}
.details__file {
  display: flex;
  flex-direction: column;
  gap: var(--space-1);
  padding: var(--space-2) 0;
  border-bottom: var(--line-thin) solid var(--color-border);
}
.details__file-head {
  display: flex;
  justify-content: space-between;
  gap: var(--space-3);
}
.details__file-name {
  overflow-wrap: anywhere;
}
.details__parts {
  color: var(--color-text-muted);
  font-size: var(--text-xs);
}
.details__actions {
  display: flex;
  gap: var(--space-2);
  width: 100%;
}
</style>
