<script setup lang="ts">
import { useI18n } from 'vue-i18n'
import { computed } from 'vue'
import PasswordInput from '../access/PasswordInput.vue'
import { useFieldLayout } from '../../lib/field-layout'
import { choicesOf, chosenOf, type SettingDraft } from '../../lib/settings'

// A setting a plugin or a kind of storage defines, edited as its kind asks: text, a secret, a whole number, on or off,
// or one of its choices, by their titles and what there is to say about each, or several where it can have several; text or a secret of several lines, such as a private key, in a field of several. Laid
// out as the FieldGroup around it is: with its description beside the control in rows, and as a chip, a small control with
// its name in it, among an item's options. What's in the slot beside stands beside a text's field, such as a button that
// picks a folder. A secret kept says so, or, where
// the form is now for another server, that it has to be typed again. The error is the form's to show, after the field is left or the form sent.
const props = defineProps<{ draft: SettingDraft; error?: string | null; otherServer?: boolean }>()
const { t } = useI18n()
const emit = defineEmits<{ blur: [] }>()
const value = defineModel<string>({ required: true })
const layout = useFieldLayout()

const definition = computed(() => props.draft.definition)
// A choice by its title, where it has one
const choices = computed(() => choicesOf(definition.value))
const several = computed({ get: () => chosenOf(value.value), set: (chosen: string[]) => (value.value = chosen.join(',')) })
const on = computed({ get: () => value.value === 'true', set: (checked: boolean) => (value.value = checked ? 'true' : 'false') })
const placeholder = computed(() =>
  definition.value.kind === 'Secret' && props.draft.isSet ? t(props.otherServer ? 'settingField.again' : 'settingField.kept') : (definition.value.default ?? undefined),
)
</script>

<template>
  <div v-if="layout === 'chips' && !definition.multiline" class="chip" :title="definition.description ?? undefined">
    <USwitch v-if="definition.kind === 'Boolean'" v-model="on" size="sm" :label="definition.title" :aria-description="definition.description ?? undefined" class="chip__switch" />
    <template v-else>
      <span class="chip__name" aria-hidden="true">{{ definition.title }}</span>
      <USelectMenu
        v-if="definition.kind === 'Choice' && definition.multiple"
        v-model="several"
        multiple
        value-key="value"
        variant="none"
        size="sm"
        :items="choices"
        :placeholder="t('settingField.none')"
        :search-input="{ placeholder: t('settingField.search') }"
        :aria-label="definition.title"
        :aria-description="definition.description ?? undefined"
        :ui="{ content: 'min-w-fit' }"
        class="chip__control"
        @blur="emit('blur')"
      />
      <USelect
        v-else-if="definition.kind === 'Choice'"
        v-model="value"
        variant="none"
        size="sm"
        :items="choices"
        :aria-label="definition.title"
        :aria-description="definition.description ?? undefined"
        :ui="{ content: 'min-w-fit' }"
        class="chip__control"
        @blur="emit('blur')"
      />
      <UInput
        v-else
        v-model="value"
        dir="auto"
        variant="none"
        size="sm"
        :type="definition.kind === 'Secret' ? 'password' : undefined"
        autocomplete="off"
        :inputmode="definition.kind === 'Number' ? 'numeric' : undefined"
        :placeholder="placeholder"
        :aria-label="definition.title"
        :aria-description="definition.description ?? undefined"
        class="chip__control chip__control--typed"
        @blur="emit('blur')"
      />
    </template>
  </div>
  <USwitch
    v-else-if="definition.kind === 'Boolean'"
    v-model="on"
    class="field"
    :label="definition.title"
    :description="definition.description ?? undefined"
  />
  <UFormField
    v-else
    class="field"
    :label="definition.title"
    :required="definition.required"
    :description="layout === 'rows' ? (definition.description ?? undefined) : undefined"
    :help="layout === 'rows' ? undefined : (definition.description ?? undefined)"
    :error="error ?? undefined"
  >
    <UTextarea
      v-if="definition.multiline && (definition.kind === 'Text' || definition.kind === 'Secret')"
      v-model="value"
      dir="auto"
      autocomplete="off"
      spellcheck="false"
      :rows="4"
      autoresize
      :maxrows="12"
      :placeholder="placeholder"
      class="w-full"
      @blur="emit('blur')"
    />
    <PasswordInput v-else-if="definition.kind === 'Secret'" v-model="value" autocomplete="off" :placeholder="placeholder" @blur="emit('blur')" />
    <USelectMenu
      v-else-if="definition.kind === 'Choice' && definition.multiple"
      v-model="several"
      multiple
      value-key="value"
      :items="choices"
      :placeholder="t('settingField.none')"
      :search-input="{ placeholder: t('settingField.search') }"
      class="w-full"
      @blur="emit('blur')"
    />
    <USelect v-else-if="definition.kind === 'Choice'" v-model="value" :items="choices" class="w-full" @blur="emit('blur')" />
    <div v-else class="beside">
      <UInput
        dir="auto"
        v-model="value"
        :inputmode="definition.kind === 'Number' ? 'numeric' : undefined"
        :placeholder="placeholder"
        class="flex-1"
        @blur="emit('blur')"
      />
      <slot name="beside" />
    </div>
  </UFormField>
</template>

<style scoped>
.beside {
  display: flex;
  gap: var(--space-2);
}
.chip {
  display: inline-flex;
  align-items: center;
  min-height: var(--control-sm);
  max-width: 100%;
  border: var(--line-thin) solid var(--color-border-strong);
  border-radius: var(--radius-md);
  font-size: var(--text-xs);
}
.chip:hover {
  background: var(--color-surface-muted);
}
.chip:focus-within {
  outline: var(--line-medium) solid var(--color-accent);
}
.chip__name {
  flex: none;
  padding-inline-start: var(--space-2);
  color: var(--color-text-muted);
}
.chip__switch {
  align-items: center;
  padding-inline: var(--space-2);
}
.chip__control {
  min-width: 0;
}
/* Something short, such as a number or a time */
.chip__control--typed {
  width: var(--chip-field-width);
}
</style>
