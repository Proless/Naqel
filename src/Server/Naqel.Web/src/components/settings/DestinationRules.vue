<script setup lang="ts">
import { useToast } from '@nuxt/ui/composables'
import { computed, onMounted, ref } from 'vue'
import { useI18n } from 'vue-i18n'
import PageSheet from '../common/PageSheet.vue'
import SmallRow from '../common/SmallRow.vue'
import { placeOf } from '../../lib/destinations'
import { ruleSubject, ruleTarget, type DestinationRule } from '../../lib/rules'
import { messageOf } from '../../lib/errors'
import { useLocations } from '../../stores/locations'
import { useSettings } from '../../stores/settings'
import PasswordSaved from './PasswordSaved.vue'
import RuleDialog from './RuleDialog.vue'

// The rules for where transfers go that are added without choosing, the first that fits first: each says what it's for
// and where to, and is turned on or off, moved, edited and removed, saved at once. A sheet of the page.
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
    toast.add({ color: 'error', icon: 'i-lucide-circle-x', title: t('settings.rules.failed'), description: messageOf(error) })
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
  <PageSheet id="rules" :title="t('settings.rules.title')" :description="t('settings.rules.description')">
    <template #actions>
      <AppButton kind="secondary" icon="i-lucide-plus" :disabled="!settings.current" @click="edit(null)">{{ t('settings.rules.add') }}</AppButton>
    </template>
    <div v-if="!settings.current" class="state"><USkeleton class="h-10 w-full" /></div>
    <ol v-else-if="rules.length > 0">
      <SmallRow v-for="(rule, index) in rules" :key="index" :title="ruleSubject(rule)" :muted="!rule.enabled">
        <template #lead>
          <USwitch :model-value="rule.enabled" :disabled="saving" :aria-label="t('settings.rules.use', { rule: ruleSubject(rule) })" @update:model-value="(on: boolean) => change(replaced(index, { ...rule, enabled: on }))" />
        </template>
        <span class="line"><UIcon name="i-lucide-corner-down-right" class="shrink-0 rtl:-scale-x-100" aria-hidden="true" /> <span class="path"><bdi>{{ ruleTarget(rule) }}</bdi></span></span>
        <PasswordSaved v-if="rule.hasPassword" />
        <span v-if="isGone(rule)" class="line line--gone"><UIcon name="i-lucide-triangle-alert" aria-hidden="true" /> {{ t('settings.rules.locationNotFound') }}</span>
        <template #actions>
          <AppButton kind="quiet" icon="i-lucide-arrow-up" :disabled="index === 0 || saving" :aria-label="t('settings.rules.up', { rule: ruleSubject(rule) })" @click="move(index, -1)" />
          <AppButton kind="quiet" icon="i-lucide-arrow-down" :disabled="index === rules.length - 1 || saving" :aria-label="t('settings.rules.down', { rule: ruleSubject(rule) })" @click="move(index, 1)" />
          <AppButton kind="quiet" icon="i-lucide-pencil" :aria-label="t('settings.rules.editOne', { rule: ruleSubject(rule) })" @click="edit(index)" />
          <AppButton kind="quiet" icon="i-lucide-trash-2" :disabled="saving" :aria-label="t('settings.rules.remove', { rule: ruleSubject(rule) })" @click="change(rules.filter((_, i) => i !== index))" />
        </template>
      </SmallRow>
    </ol>
    <p v-else class="state">{{ t('settings.rules.none') }}</p>
    <RuleDialog v-model:open="dialogOpen" :rule="edited" :run="save" />
  </PageSheet>
</template>

<style scoped>
.state {
  padding: var(--space-4);
  color: var(--color-text-muted);
}
.line {
  display: flex;
  align-items: center;
  gap: var(--space-1);
}
.line--gone {
  color: var(--color-warning);
}
.path {
  min-width: 0;
}
</style>
