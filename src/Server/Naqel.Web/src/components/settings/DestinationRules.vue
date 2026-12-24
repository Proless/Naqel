<script setup lang="ts">
import { useToast } from '@nuxt/ui/composables'
import { computed, onMounted, ref } from 'vue'
import { useI18n } from 'vue-i18n'
import { NaqelError } from '../../api/client'
import { placeOf } from '../../lib/destinations'
import { ruleSubject, ruleTarget, type DestinationRule } from '../../lib/rules'
import { useLocations } from '../../stores/locations'
import { useSettings } from '../../stores/settings'
import RuleDialog from './RuleDialog.vue'

// The rules for where transfers go that are added without choosing, the first that fits first: each says what it's for
// and where to, and is turned on or off, moved, edited and removed, saved at once. Parts: part-entries, part-entry.
const settings = useSettings()
const locations = useLocations()
const toast = useToast()
const { t } = useI18n()
onMounted(() => void locations.load().catch(() => undefined))

const rules = computed(() => settings.current?.rules ?? [])
const isGone = (rule: DestinationRule) => {
  const place = placeOf(rule.destination)
  return locations.loaded && place !== null && !locations.all.some((location) => location.name === place.name)
}

const keep = (next: DestinationRule[]) => settings.save({ ...settings.current!, rules: next })
const saving = ref(false)
async function change(next: DestinationRule[]): Promise<void> {
  saving.value = true
  try {
    await keep(next)
  } catch (error) {
    toast.add({ color: 'error', icon: 'i-lucide-circle-x', title: t('settings.rules.failed'), description: error instanceof NaqelError ? error.message : String(error) })
  } finally {
    saving.value = false
  }
}
const replaced = (index: number, rule: DestinationRule) => rules.value.map((each, i) => (i === index ? rule : each))
function move(index: number, by: -1 | 1): void {
  const next = [...rules.value]
  const [rule] = next.splice(index, 1)
  next.splice(index + by, 0, rule!)
  void change(next)
}

const editing = ref<number | null>(null)
const dialogOpen = ref(false)
function edit(index: number | null): void {
  editing.value = index
  dialogOpen.value = true
}
const edited = computed(() => (editing.value === null ? null : (rules.value[editing.value] ?? null)))
const save = async (rule: DestinationRule) => void (await keep(editing.value === null ? [...rules.value, rule] : replaced(editing.value, rule)))
</script>

<template>
  <USkeleton v-if="!settings.current" class="h-24 w-full" />
  <div v-else class="rules part-entries">
    <ol v-if="rules.length > 0" class="rules__list">
      <li v-for="(rule, index) in rules" :key="index" class="rule part-entry" :class="{ 'rule--off': !rule.enabled }">
        <USwitch :model-value="rule.enabled" :disabled="saving" :aria-label="t('settings.rules.use', { rule: ruleSubject(rule) })" @update:model-value="(on: boolean) => change(replaced(index, { ...rule, enabled: on }))" />
        <div class="rule__text">
          <span class="rule__subject">{{ ruleSubject(rule) }}</span>
          <span class="rule__target"><UIcon name="i-lucide-corner-down-right" class="shrink-0 rtl:-scale-x-100" aria-hidden="true" /> <bdi class="rule__path numeric">{{ ruleTarget(rule) }}</bdi></span>
          <span v-if="isGone(rule)" class="rule__gone"><UIcon name="i-lucide-triangle-alert" aria-hidden="true" /> {{ t('settings.rules.gone') }}</span>
        </div>
        <div class="rule__actions">
          <AppButton kind="quiet" size="sm" icon="i-lucide-arrow-up" :disabled="index === 0 || saving" :aria-label="t('settings.rules.up', { rule: ruleSubject(rule) })" @click="move(index, -1)" />
          <AppButton kind="quiet" size="sm" icon="i-lucide-arrow-down" :disabled="index === rules.length - 1 || saving" :aria-label="t('settings.rules.down', { rule: ruleSubject(rule) })" @click="move(index, 1)" />
          <AppButton kind="quiet" size="sm" icon="i-lucide-pencil" :aria-label="t('settings.rules.editOne', { rule: ruleSubject(rule) })" @click="edit(index)" />
          <AppButton kind="danger-quiet" size="sm" icon="i-lucide-trash-2" :disabled="saving" :aria-label="t('settings.rules.remove', { rule: ruleSubject(rule) })" @click="change(rules.filter((_, i) => i !== index))" />
        </div>
      </li>
    </ol>
    <p v-else class="rules__none">{{ t('settings.rules.none') }}</p>
    <AppButton kind="secondary" icon="i-lucide-plus" class="self-start" @click="edit(null)">{{ t('settings.rules.add') }}</AppButton>
    <RuleDialog v-model:open="dialogOpen" :rule="edited" :run="save" />
  </div>
</template>

<style scoped>
.rules {
  display: flex;
  flex-direction: column;
  gap: var(--space-3);
}
.rules__none {
  color: var(--color-text-muted);
  font-size: var(--text-sm);
}
.rules__list {
  display: flex;
  flex-direction: column;
  margin: 0;
  padding: 0;
  border: var(--line-thin) solid var(--color-border);
  border-radius: var(--radius-md);
  list-style: none;
}
.rule {
  display: flex;
  flex-wrap: wrap;
  align-items: center;
  gap: var(--space-2) var(--space-3);
  padding: var(--space-2) var(--space-3);
}
.rule + .rule {
  border-top: var(--line-thin) solid var(--color-border);
}
.rule__text {
  display: flex;
  flex: 1 1 var(--rule-width);
  flex-direction: column;
  min-width: 0;
  overflow-wrap: anywhere;
}
.rule--off .rule__text {
  color: var(--color-text-muted);
}
.rule__subject {
  font-weight: var(--weight-medium);
}
.rule__target {
  display: flex;
  align-items: center;
  gap: var(--space-1);
  color: var(--color-text-muted);
  font-size: var(--text-xs);
}
.rule__path {
  min-width: 0;
}
.rule__gone {
  display: flex;
  align-items: center;
  gap: var(--space-1);
  color: var(--color-warning);
  font-size: var(--text-xs);
}
.rule__actions {
  display: flex;
  margin-inline-start: auto;
}
</style>
