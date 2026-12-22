<script setup lang="ts">
import NavMenu from '../nav/NavMenu.vue'
import Wordmark from './Wordmark.vue'
import { useI18n } from 'vue-i18n'
import { onMounted } from 'vue'
import { useSections } from '../../composables/useSections'
import { usePlugins } from '../../stores/plugins'

// The side bar (9d): the wordmark, the sections in groups over the design's ornament, the plugins' pages among them, and
// the settings and About at its foot; of a fixed width, and a drawer on smaller screens. Its own colours in both schemes (--color-nav-…), so
// Nuxt UI's are set anew inside it. A design decorates it as part-nav, part-nav-brand and part-nav-ornament.
const { sections, more } = useSections()
const { t } = useI18n()
const plugins = usePlugins()
// The plugins' pages are among the sections
onMounted(() => {
  if (!plugins.loaded) void plugins.load().catch(() => undefined)
})
</script>

<template>
  <UDashboardSidebar
    id="sections"
    :resizable="false"
    :collapsible="false"
    :default-size="224"
    :min-size="224"
    :max-size="224"
    :ui="{
      root: 'part-nav border-e-0',
      content: 'part-nav',
      header: 'h-auto px-5 pt-6 pb-4',
      body: 'px-3 gap-5',
      footer: 'part-nav-foot flex-col items-stretch px-3 py-3',
    }"
  >
    <template #header>
      <RouterLink to="/" class="part-nav-brand" :aria-label="t('app.name')">
        <Wordmark />
      </RouterLink>
    </template>
    <template #default>
      <div class="part-nav-ornament" aria-hidden="true"><div class="ornament" /></div>
      <NavMenu :groups="sections" :label="t('nav.sections')" />
    </template>
    <template #footer>
      <NavMenu :groups="more" :label="t('nav.more')" />
    </template>
  </UDashboardSidebar>
</template>

<style>
/* Here and in the drawer that holds it on smaller screens, which isn't inside this component */
.part-nav {
  --ui-bg: var(--color-nav);
  --ui-bg-elevated: var(--color-nav-raised);
  --ui-text: var(--color-nav-text);
  --ui-text-highlighted: var(--color-nav-text);
  --ui-text-muted: var(--color-nav-muted);
  --ui-text-dimmed: var(--color-nav-muted);
  --ui-text-toned: var(--color-nav-muted);
  --ui-border: var(--color-nav-border);
  --ui-primary: var(--color-nav-accent);
  --color-text: var(--color-nav-text);
  --color-text-muted: var(--color-nav-muted);
  /* Nuxt UI positions it: relative beside the page, fixed in the drawer */
  isolation: isolate;
  background: var(--color-nav);
  color: var(--color-nav-text);
}
.part-nav-ornament {
  position: absolute;
  inset: 0;
  z-index: -1;
}
.part-nav-ornament .ornament {
  --ornament-color: var(--color-nav-ornament);
  position: absolute;
  inset: 0;
}
.part-nav-brand {
  display: block;
  border-radius: var(--radius-md);
}
.part-nav-brand:focus-visible {
  outline: var(--line-medium) solid var(--color-nav-accent);
  outline-offset: var(--space-1);
}
.part-nav-foot {
  border-top: var(--line-thin) solid var(--color-nav-border);
}
</style>
