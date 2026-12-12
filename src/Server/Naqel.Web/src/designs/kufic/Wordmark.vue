<script setup lang="ts">
// Naqel's wordmark (ADR-0025): a khatam, the eight-pointed star of two squares, carrying an arrow down; the name in
// Arabic, ناقل ("carrier"), in Kufi; and "Naqel" in small capitals. Compact, it's the mark and the Latin name in a row.
// The link around it names it, so all of it is hidden from screen readers.
defineProps<{ compact?: boolean }>()
</script>

<template>
  <span class="wordmark" :class="{ 'wordmark--compact': compact }" aria-hidden="true">
    <svg class="wordmark__mark" viewBox="0 0 48 48" fill="none">
      <path class="wordmark__star" d="M24 2L30.44 8.44H39.56V17.56L46 24L39.56 30.44V39.56H30.44L24 46L17.56 39.56H8.44V30.44L2 24L8.44 17.56V8.44H17.56Z" />
      <path class="wordmark__frame" d="M24 2L46 24L24 46L2 24Z M8.44 8.44H39.56V39.56H8.44Z" />
      <path class="wordmark__arrow" d="M24 14V32M17 26L24 33L31 26" />
    </svg>
    <span class="wordmark__names">
      <span v-if="!compact" class="wordmark__arabic" lang="ar">ناقل</span>
      <span class="wordmark__latin">Naqel</span>
    </span>
  </span>
</template>

<style scoped>
.wordmark {
  display: flex;
  align-items: center;
  gap: var(--space-3);
  color: var(--color-text);
}
.wordmark__mark {
  width: var(--tile-lg);
  height: var(--tile-lg);
  flex: none;
}
.wordmark__star {
  fill: var(--color-accent);
}
:global(.part-nav) .wordmark__star {
  fill: var(--color-nav-accent);
}
.wordmark__frame {
  stroke: var(--color-on-accent);
  stroke-width: 1.25;
  opacity: 0.55;
}
:global(.part-nav) .wordmark__frame {
  stroke: var(--color-nav);
}
.wordmark__arrow {
  stroke: var(--color-on-accent);
  stroke-width: 3;
  stroke-linecap: round;
  stroke-linejoin: round;
}
:global(.part-nav) .wordmark__arrow {
  stroke: var(--color-nav);
}
.wordmark__names {
  display: flex;
  flex-direction: column;
  line-height: 1;
}
.wordmark__arabic {
  font-family: var(--font-heading);
  font-size: var(--text-wordmark);
  font-weight: var(--weight-semibold);
  line-height: 1.05;
}
.wordmark__latin {
  margin-top: var(--space-0-5);
  color: var(--color-text-muted);
  font-size: var(--text-2xs);
  font-weight: var(--weight-medium);
  letter-spacing: var(--tracking-wordmark);
  text-transform: uppercase;
}
.wordmark--compact {
  gap: var(--space-2);
}
.wordmark--compact .wordmark__mark {
  width: var(--tile-sm);
  height: var(--tile-sm);
}
.wordmark--compact .wordmark__latin {
  margin: 0;
  color: var(--color-text);
  font-family: var(--font-heading);
  font-size: var(--text-lg);
  font-weight: var(--weight-semibold);
  letter-spacing: var(--tracking-wordmark-compact);
  text-transform: none;
}
</style>
