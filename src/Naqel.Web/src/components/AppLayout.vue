<script setup lang="ts">
import { computed, h } from 'vue'
import { RouterLink, useRoute } from 'vue-router'
import { NAlert, NButton, NFlex, NLayout, NLayoutContent, NLayoutHeader, NLayoutSider, NMenu, NTag, NText } from 'naive-ui'
import type { MenuOption } from 'naive-ui'
import { useNaqel } from '../state/naqel'
import type { JobFilter } from '../state/jobs'

const naqel = useNaqel()
const route = useRoute()

function link(label: string, to: string, count?: () => number): MenuOption['label'] {
  return () =>
    h(RouterLink, { to }, () =>
      count === undefined
        ? label
        : h(NFlex, { justify: 'space-between', align: 'center', wrap: false }, () => [
            h('span', label),
            h(NText, { depth: 3 }, () => String(count())),
          ]),
    )
}

const downloads = (label: string, filter: JobFilter): MenuOption => ({
  key: `downloads-${filter}`,
  label: link(label, `/downloads/${filter}`, () => naqel.jobs.counts.value[filter]),
})

// The same sections as the desktop app's side bar
const menu: MenuOption[] = [
  {
    type: 'group',
    key: 'downloads',
    label: 'Downloads',
    children: [
      downloads('All', 'all'),
      downloads('Active', 'active'),
      downloads('Completed', 'completed'),
      downloads('Failed', 'failed'),
    ],
  },
  {
    type: 'group',
    key: 'manage',
    label: 'Manage',
    children: [
      { key: 'locations', label: link('Locations', '/locations') },
      { key: 'plugins', label: link('Plugins', '/plugins') },
      { key: 'accounts', label: link('Accounts', '/accounts') },
    ],
  },
  { key: 'settings', label: link('Settings', '/settings') },
]

const selected = computed(() =>
  route.name === 'downloads' ? `downloads-${String(route.params.filter)}` : String(route.name ?? ''),
)

const status = computed(() => {
  switch (naqel.status.value) {
    case 'live':
      return { type: 'success' as const, text: 'Connected' }
    case 'connecting':
      return { type: 'info' as const, text: 'Connecting' }
    default:
      return { type: 'warning' as const, text: 'Offline, trying again' }
  }
})
</script>

<template>
  <NLayout position="absolute">
    <NLayoutHeader bordered class="header">
      <NFlex justify="space-between" align="center">
        <NFlex align="center" :size="12">
          <strong class="title">Naqel</strong>
          <NText depth="3" v-if="naqel.info.value">{{ naqel.info.value.version }}</NText>
        </NFlex>
        <NFlex align="center" :size="12">
          <NTag :type="status.type" size="small" round data-testid="status">{{ status.text }}</NTag>
          <NButton v-if="naqel.access.value?.passwordSet" size="small" quaternary @click="naqel.signOut()">
            Sign out
          </NButton>
        </NFlex>
      </NFlex>
    </NLayoutHeader>
    <NLayout has-sider position="absolute" style="top: 49px">
      <NLayoutSider bordered collapse-mode="width" :collapsed-width="0" :width="220" show-trigger="arrow-circle" :native-scrollbar="false">
        <NMenu :options="menu" :value="selected" />
      </NLayoutSider>
      <NLayoutContent content-style="padding: 16px 24px" :native-scrollbar="false">
        <NAlert v-if="naqel.access.value && !naqel.access.value.passwordSet" type="warning" class="open" data-testid="no-password">
          This server has no password, so anyone who can reach it can use it. Give it one before it can be reached from
          outside a network you trust.
        </NAlert>
        <slot />
      </NLayoutContent>
    </NLayout>
  </NLayout>
</template>

<style scoped>
.header {
  height: 49px;
  padding: 0 16px;
  display: flex;
  flex-direction: column;
  justify-content: center;
}
.title {
  font-size: 18px;
}
.open {
  margin-bottom: 16px;
}
</style>
