<script setup lang="ts">
import { computed } from 'vue'
import { jobSorts, type JobSort } from '../../lib/actions'

// Above the list: select all, search, sort and density; with a selection, what can be done with all of it
const props = defineProps<{ shown: number; selected: number; canPause: number; canResume: number; failed: number }>()
const emit = defineEmits<{ selectAll: [selected: boolean]; pause: []; resume: []; remove: []; clear: [] }>()
const search = defineModel<string>('search', { default: '' })
const sort = defineModel<JobSort>('sort', { default: 'newest' })
const density = defineModel<'comfortable' | 'compact'>('density', { default: 'comfortable' })

const all = computed<boolean | 'indeterminate'>({
  get: () => (props.selected === 0 ? false : props.selected === props.shown ? true : 'indeterminate'),
  set: (value) => emit('selectAll', value === true),
})
</script>

<template>
  <div class="toolbar" :class="{ 'toolbar--selecting': selected > 0 }" role="toolbar" :aria-label="selected > 0 ? 'Selected transfers' : 'Transfers'">
    <UCheckbox v-model="all" :disabled="shown === 0" :aria-label="selected > 0 ? 'Select none' : 'Select all'" />
    <template v-if="selected === 0">
      <UInput v-model="search" icon="i-lucide-search" placeholder="Filter by name" aria-label="Filter by name" class="toolbar__search" />
      <div class="toolbar__end">
        <USelect v-model="sort" :items="jobSorts" aria-label="Sort" class="w-40" />
        <UFieldGroup class="toolbar__density">
          <UButton
            v-for="mode in ['comfortable', 'compact'] as const"
            :key="mode"
            color="neutral"
            :variant="density === mode ? 'subtle' : 'outline'"
            :aria-pressed="density === mode"
            @click="density = mode"
          >
            {{ mode === 'comfortable' ? 'Comfortable' : 'Compact' }}
          </UButton>
        </UFieldGroup>
      </div>
    </template>
    <template v-else>
      <span class="toolbar__count tabular" role="status">{{ selected }} selected</span>
      <div class="toolbar__end">
        <UButton v-if="canPause > 0" color="neutral" variant="outline" icon="i-lucide-pause" @click="emit('pause')">Pause</UButton>
        <UButton v-if="canResume > 0" color="neutral" variant="outline" :icon="failed === canResume ? 'i-lucide-rotate-ccw' : 'i-lucide-play'" @click="emit('resume')">
          {{ failed === canResume ? 'Retry' : 'Resume' }}
        </UButton>
        <UButton color="error" variant="soft" icon="i-lucide-trash-2" @click="emit('remove')">Remove</UButton>
        <UButton color="neutral" variant="ghost" @click="emit('clear')">Clear selection</UButton>
      </div>
    </template>
  </div>
</template>

<style scoped>
.toolbar {
  display: flex;
  align-items: center;
  gap: var(--space-3);
  min-height: var(--toolbar-height);
  padding: var(--space-2) var(--space-4);
  border-bottom: var(--line-thin) solid var(--color-border);
}
.toolbar--selecting {
  background: var(--color-accent-soft);
}
.toolbar__search {
  width: 100%;
  max-width: var(--search-width);
}
.toolbar__end {
  display: flex;
  align-items: center;
  gap: var(--space-2);
  margin-left: auto;
}
.toolbar__count {
  font-weight: var(--weight-medium);
}
@media (max-width: 767px) {
  .toolbar__density {
    display: none;
  }
}
@media (max-width: 639px) {
  .toolbar {
    flex-wrap: wrap;
  }
  .toolbar__search {
    max-width: none;
    flex: 1;
  }
  .toolbar__end {
    margin-left: 0;
  }
}
</style>
