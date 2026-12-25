<script setup lang="ts">
import { useI18n } from 'vue-i18n'
import { computed } from 'vue'
import { passwordStrength, strengths } from '../../lib/password-strength'

const { t } = useI18n()

// How strong a password being typed looks, as four marks and a word: only shown, as any password is taken. Weak in
// the danger colour, fair in the warning one, good and strong in the success one.
const props = defineProps<{ password: string }>()
const level = computed(() => passwordStrength(props.password))
const filled = computed(() => (level.value ? strengths.indexOf(level.value) + 1 : 0))
</script>

<template>
  <div v-if="level" class="strength" :class="`strength--${level}`" data-testid="password-strength">
    <div class="strength__marks" aria-hidden="true">
      <span v-for="index in strengths.length" :key="index" class="strength__mark" :class="{ 'strength__mark--on': index <= filled }" />
    </div>
    <span class="strength__word" aria-live="polite">{{ t('access.setPassword.strength.label', { level: t(`access.setPassword.strength.${level}`) }) }}</span>
  </div>
</template>

<style scoped>
.strength {
  display: flex;
  align-items: center;
  gap: var(--space-3);
  margin-block-start: var(--space-2);
  --strength-color: var(--color-success);
}
.strength--weak {
  --strength-color: var(--color-danger);
}
.strength--fair {
  --strength-color: var(--color-warning);
}
.strength__marks {
  display: flex;
  flex: 1;
  gap: var(--space-1);
}
.strength__mark {
  flex: 1;
  height: var(--space-1);
  border-radius: var(--space-1);
  background: var(--color-border);
}
.strength__mark--on {
  background: var(--strength-color);
}
.strength__word {
  color: var(--strength-color);
  font-size: var(--text-xs);
  white-space: nowrap;
}
</style>
