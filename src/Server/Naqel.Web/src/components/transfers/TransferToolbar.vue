<script setup lang="ts">
import { useI18n } from 'vue-i18n'
import { computed } from 'vue'
import { jobSorts, type JobSort } from '../../lib/actions'

// Above the list: select all, search, sort and density; with a selection, what can be done with all of it
const props = defineProps<{ shown: number; selected: number; canPause: number; canResume: number; failed: number }>()
const emit = defineEmits<{ selectAll: [selected: boolean]; pause: []; resume: []; remove: []; clear: [] }>()
const search = defineModel<string>('search', { default: '' })
const sort = defineModel<JobSort>('sort', { default: 'newest' })
const { t } = useI18n()
const density = defineModel<'comfortable' | 'compact'>('density', { default: 'comfortable' })

const all = computed<boolean | 'indeterminate'>({
  get: () => (props.selected === 0 ? false : props.selected === props.shown ? true : 'indeterminate'),
  set: (value) => emit('selectAll', value === true),
})
</script>

<template>
  <div class="toolbar" :class="{ 'toolbar--selecting': selected > 0 }" role="toolbar" :aria-label="selected > 0 ? t('transfers.toolbar.selectedTransfers') : t('transfers.toolbar.transfers')">
    <UCheckbox v-model="all" :disabled="shown === 0" :aria-label="selected > 0 ? t('transfers.toolbar.selectNone') : t('transfers.toolbar.selectAll')" />
    <template v-if="selected === 0">
      <UInput v-model="search" dir="auto" icon="i-lucide-search" :placeholder="t('transfers.toolbar.search')" :aria-label="t('transfers.toolbar.search')" class="toolbar__search" />
      <div class="toolbar__end">
        <USelect v-model="sort" :items="jobSorts" :aria-label="t('transfers.toolbar.sort')" class="w-40" />
        <UFieldGroup class="toolbar__density">
          <UButton
            v-for="mode in ['comfortable', 'compact'] as const"
            :key="mode"
            color="neutral"
            :variant="density === mode ? 'subtle' : 'outline'"
            :aria-pressed="density === mode"
            @click="density = mode"
          >
            {{ t(`transfers.toolbar.${mode}`) }}
          </UButton>
        </UFieldGroup>
      </div>
    </template>
    <template v-else>
      <span class="toolbar__count tabular" role="status">{{ t('transfers.toolbar.selected', { count: selected }) }}</span>
      <div class="toolbar__end">
        <AppButton kind="secondary" v-if="canPause > 0" icon="i-lucide-pause" @click="emit('pause')">{{ t('transfers.toolbar.pause') }}</AppButton>
        <AppButton kind="secondary" v-if="canResume > 0" :icon="failed === canResume ? 'i-lucide-rotate-ccw' : 'i-lucide-play'" @click="emit('resume')">
          {{ failed === canResume ? t('transfers.toolbar.retry') : t('transfers.toolbar.resume') }}
        </AppButton>
        <AppButton kind="danger-quiet" icon="i-lucide-trash-2" @click="emit('remove')">{{ t('transfers.toolbar.remove') }}</AppButton>
        <AppButton kind="quiet" @click="emit('clear')">{{ t('transfers.toolbar.clear') }}</AppButton>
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
  margin-inline-start: auto;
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
    margin-inline-start: 0;
  }
}
</style>
