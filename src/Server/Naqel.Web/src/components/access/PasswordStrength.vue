<script setup lang="ts">
import { useI18n } from 'vue-i18n'
import { computed } from 'vue'
import { passwordStrength, strengths } from '../../lib/password-strength'

const { t } = useI18n()

// How strong a password being typed looks, as four marks and a word: only shown, as any password is taken. Weak in
// the danger colour, fair in the warning one, good and strong in the success one. A design draws it as part-strength
// (--weak, --fair, --good or --strong), with part-strength__marks, part-strength__mark (--on) and part-strength__word.
const props = defineProps<{ password: string }>()
const level = computed(() => passwordStrength(props.password))
const filled = computed(() => (level.value ? strengths.indexOf(level.value) + 1 : 0))
</script>

<template>
  <div v-if="level" class="part-strength" :class="`part-strength--${level}`" data-testid="password-strength">
    <div class="part-strength__marks" aria-hidden="true">
      <span v-for="index in strengths.length" :key="index" class="part-strength__mark" :class="{ 'part-strength__mark--on': index <= filled }" />
    </div>
    <span class="part-strength__word" aria-live="polite">{{ t('access.setPassword.strength.label', { level: t(`access.setPassword.strength.${level}`) }) }}</span>
  </div>
</template>

<style scoped>
.part-strength {
  display: flex;
  align-items: center;
  gap: var(--space-3);
  margin-block-start: var(--space-2);
  --strength-color: var(--color-success);
}
.part-strength--weak {
  --strength-color: var(--color-danger);
}
.part-strength--fair {
  --strength-color: var(--color-warning);
}
.part-strength__marks {
  display: flex;
  flex: 1;
  gap: var(--space-1);
}
.part-strength__mark {
  flex: 1;
  height: var(--line-thick);
  border-radius: var(--line-thick);
  background: var(--color-border);
}
.part-strength__mark--on {
  background: var(--strength-color);
}
.part-strength__word {
  color: var(--strength-color);
  font-size: var(--text-xs);
  white-space: nowrap;
}
</style>
