<script setup lang="ts">
import { computed, onMounted, ref } from 'vue'
import { useI18n } from 'vue-i18n'
import { useRoute, useRouter } from 'vue-router'
import ListGroup from '../components/common/ListGroup.vue'
import AppLogo from '../components/layout/AppLogo.vue'
import PluginPublisherDialog from '../components/plugins/PluginPublisherDialog.vue'
import { usePluginInstall } from '../composables/usePluginInstall'
import { messageOf } from '../lib/errors'
import { byCategory, pluginsToOffer, usesOf } from '../lib/plugins'
import { usePlugins } from '../stores/plugins'
import { useSettings } from '../stores/settings'

// The first page of a new Naqel, which comes without plugins: Naqel's own to choose from, none chosen, or to go on without. It
// shows once; what couldn't be installed stays chosen, to try again
const plugins = usePlugins()
const settings = useSettings()
const route = useRoute()
const router = useRouter()
const { t } = useI18n()
const { install, asking, answer } = usePluginInstall()

const offered = computed(() => pluginsToOffer(plugins.found ?? [], plugins.all))
const groups = computed(() => byCategory(offered.value))
const chosen = ref<string[]>([])
const problem = ref<string | null>(null)
const searching = ref(true)
const working = ref(false)

async function search(): Promise<void> {
  searching.value = true
  problem.value = null
  try {
    await Promise.all([plugins.search(''), plugins.load()])
  } catch (failure) {
    problem.value = messageOf(failure)
  } finally {
    searching.value = false
  }
}
onMounted(() => void search())

function choose(id: string, on: boolean): void {
  chosen.value = on ? [...chosen.value, id] : chosen.value.filter((each) => each !== id)
}

async function installChosen(): Promise<void> {
  working.value = true
  try {
    for (const id of [...chosen.value]) {
      // As it's offered now: who it's from may be known since the one before
      const found = offered.value.find((each) => each.id === id)
      if (!found || (await install(found)) || !offered.value.some((each) => each.id === id)) choose(id, false)
    }
    if (chosen.value.length === 0) await goOn()
  } finally {
    working.value = false
  }
}

async function goOn(): Promise<void> {
  await settings.pluginsOffered().catch(() => undefined)
  await router.replace(typeof route.query.next === 'string' ? route.query.next : '/')
}
</script>

<template>
  <main class="choose">
    <AppLogo />
    <form class="choose__sheet" novalidate data-testid="choose-plugins" @submit.prevent="installChosen">
      <header class="choose__head">
        <h1 class="choose__title headline">{{ t('plugins.choose.title') }}</h1>
        <p class="choose__text">{{ t('plugins.choose.description') }}</p>
      </header>
      <div v-if="searching" class="choose__loading" :aria-label="t('plugins.search.searching')" aria-busy="true">
        <USkeleton v-for="row in 4" :key="row" class="h-14 w-full" />
      </div>
      <div v-else-if="problem" class="choose__problem">
        <UAlert color="error" variant="subtle" icon="i-lucide-circle-x" :title="t('plugins.search.failed')" :description="problem" />
        <AppButton kind="secondary" class="self-start" @click="search">{{ t('common.tryAgain') }}</AppButton>
      </div>
      <UEmpty v-else-if="offered.length === 0" icon="i-lucide-puzzle" :title="t('plugins.search.noneAtAll')" variant="naked" class="py-10" />
      <ul v-else class="choose__groups">
        <ListGroup v-for="group in groups" :key="group.category" :title="group.title">
          <li v-for="found in group.plugins" :key="found.id" class="choose__plugin" :data-package="found.id">
            <UCheckbox :model-value="chosen.includes(found.id)" :label="found.title" :disabled="working" @update:model-value="(on) => choose(found.id, on === true)">
              <template #description>
                <span class="choose__about">{{ found.description }}</span>
                <span v-for="use in usesOf(found)" :key="use" class="choose__about">{{ use }}</span>
              </template>
            </UCheckbox>
          </li>
        </ListGroup>
      </ul>
      <footer class="choose__foot">
        <p class="choose__text choose__later">{{ t('plugins.choose.later') }}</p>
        <AppButton kind="secondary" :disabled="working" @click="goOn">{{ t('plugins.choose.skip') }}</AppButton>
        <AppButton type="submit" :loading="working" :disabled="chosen.length === 0">{{ t('plugins.choose.install', { count: Math.max(1, chosen.length) }) }}</AppButton>
      </footer>
    </form>
    <PluginPublisherDialog :asking="asking" @answer="answer" />
  </main>
</template>

<style scoped>
.choose {
  display: flex;
  flex-direction: column;
  align-items: center;
  justify-content: center;
  gap: var(--space-6);
  min-height: 100dvh;
  padding: var(--space-6) var(--space-4);
  background: var(--color-surface-side);
}
.choose__sheet {
  width: 100%;
  max-width: var(--first-width);
  border: var(--line-thin) solid var(--color-border);
  border-radius: var(--radius-lg);
  background: var(--color-surface-raised);
  box-shadow: var(--shadow-md);
}
.choose__head {
  display: flex;
  flex-direction: column;
  gap: var(--space-1);
  padding: var(--space-6) var(--space-4) var(--space-4);
  border-bottom: var(--line-thin) solid var(--color-border);
}
.choose__title {
  font-size: var(--text-xl);
}
.choose__text {
  color: var(--color-text-muted);
}
.choose__loading,
.choose__problem {
  display: flex;
  flex-direction: column;
  gap: var(--space-3);
  padding: var(--space-4);
}
.choose__groups {
  margin: 0;
  padding: 0;
  list-style: none;
}
.choose__plugin {
  margin-inline: var(--space-4);
  padding-block: var(--space-3);
}
.choose__plugin + .choose__plugin {
  border-top: var(--line-thin) solid var(--color-divider);
}
.choose__about {
  display: block;
}
/* In sight, however long the list is */
.choose__foot {
  position: sticky;
  bottom: 0;
  display: flex;
  flex-wrap: wrap;
  align-items: center;
  justify-content: flex-end;
  gap: var(--space-2);
  padding: var(--space-3) var(--space-4);
  border-top: var(--line-thin) solid var(--color-border);
  border-radius: 0 0 var(--radius-lg) var(--radius-lg);
  background: var(--color-surface-raised);
}
.choose__later {
  flex: 1 1 var(--form-width);
  font-size: var(--text-sm);
}
@media (max-width: 639px) {
  .choose__later {
    flex-basis: 100%;
  }
}
</style>
