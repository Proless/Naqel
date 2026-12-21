<script setup lang="ts">
import { useI18n } from 'vue-i18n'
import { computed } from 'vue'
import PageHeader from '../components/layout/PageHeader.vue'
import PageSection from '../components/common/PageSection.vue'
import { appLibraries, desktopLibraries, project, webLibraries } from '../lib/about'
import { useServer } from '../stores/server'

const { t } = useI18n()

// What Naqel is: its version, whether it's this computer's or a server, where to find more, and what it's built on
const server = useServer()
const desktop = computed(() => server.access?.desktop ?? false)
const facts = computed(() => {
  const info = server.info
  return [
    { term: t('about.version'), value: info?.version ?? '…', numeric: true },
    { term: t('about.runsAs'), value: desktop.value ? t('about.asDesktop') : t('about.asServer') },
    { term: t('about.files'), value: info?.localFiles ? t('about.filesAnywhere') : t('about.filesLocations') },
    {
      term: t('about.contracts'),
      value: info?.contractVersions?.length ? info.contractVersions.map((version) => t('about.contract', { version })).join(', ') : '…',
      numeric: true,
    },
  ]
})
const links = computed(() => [
  { label: t('about.links.source'), description: t('about.links.sourceDescription'), icon: 'i-lucide-code', to: project.repository },
  { label: t('about.links.problem'), description: t('about.links.problemDescription'), icon: 'i-lucide-bug', to: project.issues },
  { label: t('about.links.docs'), description: t('about.links.docsDescription'), icon: 'i-lucide-book-open', to: project.docs },
  { label: t('about.links.licence'), description: t('about.links.licenceDescription'), icon: 'i-lucide-scale', to: project.licence },
])
const libraries = computed(() => [
  { title: t('about.libraries.web'), items: webLibraries },
  { title: desktop.value ? t('about.libraries.app') : t('about.libraries.server'), items: appLibraries },
  ...(desktop.value ? [{ title: t('about.libraries.desktop'), items: desktopLibraries }] : []),
])
</script>

<template>
  <div class="page">
    <PageHeader :title="t('nav.about')" />
    <div class="pair">
      <PageSection id="naqel" :title="t('about.naqel.title')" :description="t('about.naqel.description')">
        <dl class="facts">
          <template v-for="fact in facts" :key="fact.term">
            <dt>{{ fact.term }}</dt>
            <dd :class="{ numeric: fact.numeric }">{{ fact.value }}</dd>
          </template>
        </dl>
      </PageSection>
      <PageSection id="links" :title="t('about.links.title')">
        <ul class="links">
          <li v-for="link in links" :key="link.label">
            <a :href="link.to" target="_blank" rel="noopener noreferrer" class="link">
              <UIcon :name="link.icon" class="link__icon" aria-hidden="true" />
              <span class="link__text">
                <span class="link__label">{{ link.label }}</span>
                <span class="link__description">{{ link.description }}</span>
              </span>
              <UIcon name="i-lucide-external-link" class="link__out" aria-hidden="true" />
            </a>
          </li>
        </ul>
      </PageSection>
    </div>
    <PageSection id="libraries" :title="t('about.libraries.title')" :description="t('about.libraries.description')">
      <div v-for="group in libraries" :key="group.title" class="libraries">
        <h3 class="libraries__title">{{ group.title }}</h3>
        <ul class="libraries__list">
          <li v-for="library in group.items" :key="library.name" class="library">
            <a :href="library.url" target="_blank" rel="noopener noreferrer" class="library__name">{{ library.name }}</a>
            <span class="library__licence">{{ library.licence }}</span>
          </li>
        </ul>
      </div>
    </PageSection>
  </div>
</template>

<style scoped>
.page {
  max-width: var(--content-max-width);
}
.pair {
  display: grid;
  grid-template-columns: repeat(2, minmax(0, 1fr));
  gap: var(--space-8);
  margin-bottom: var(--space-10);
}
.pair > .section + .section {
  margin-top: 0;
}
@media (max-width: 1023px) {
  .pair {
    grid-template-columns: minmax(0, 1fr);
    margin-bottom: var(--space-8);
  }
}
.facts {
  display: grid;
  grid-template-columns: max-content minmax(0, 1fr);
  gap: var(--space-2) var(--space-6);
  margin: 0;
}
.facts dt {
  color: var(--color-text-muted);
}
.facts dd {
  margin: 0;
  overflow-wrap: anywhere;
}
.links,
.libraries__list {
  margin: 0;
  padding: 0;
  list-style: none;
}
.links {
  display: flex;
  flex-direction: column;
  margin: calc(-1 * var(--space-2));
}
.link {
  display: flex;
  align-items: center;
  gap: var(--space-3);
  padding: var(--space-2);
  border-radius: var(--radius-md);
  color: var(--color-text);
}
.link:hover {
  background: var(--color-surface-muted);
}
.link:focus-visible {
  outline: var(--line-medium) solid var(--color-accent);
  outline-offset: var(--focus-offset);
}
.link__icon {
  flex: none;
  color: var(--color-text-muted);
  font-size: var(--text-lg);
}
.link__text {
  display: flex;
  flex: 1;
  flex-direction: column;
  min-width: 0;
}
.link__label {
  font-weight: var(--weight-medium);
}
.link__description {
  color: var(--color-text-muted);
  font-size: var(--text-xs);
}
.link__out {
  flex: none;
  color: var(--color-text-muted);
}
.libraries + .libraries {
  margin-top: var(--space-2);
}
.libraries__title {
  margin-bottom: var(--space-2);
  color: var(--color-text-muted);
  font-size: var(--text-xs);
  font-weight: var(--weight-semibold);
}
.libraries__list {
  display: grid;
  grid-template-columns: repeat(auto-fill, minmax(var(--card-min-width), 1fr));
  gap: var(--space-1) var(--space-4);
}
.library {
  display: flex;
  align-items: baseline;
  justify-content: space-between;
  gap: var(--space-2);
}
.library__name {
  color: var(--color-text);
  text-decoration: underline;
  text-decoration-color: var(--color-border);
  text-underline-offset: var(--underline-offset);
}
.library__name:hover {
  text-decoration-color: currentColor;
}
.library__licence {
  color: var(--color-text-muted);
  font-size: var(--text-xs);
  white-space: nowrap;
}
</style>
