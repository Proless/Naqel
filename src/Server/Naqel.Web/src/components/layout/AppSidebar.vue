<script setup lang="ts">
import { Activity, ChevronsLeft, ChevronsRight, CircleCheck, CircleX, Folder, List, Puzzle, Settings, User } from 'lucide-vue-next'
import type { Component } from 'vue'
import BaseTooltip from '../ui/BaseTooltip.vue'
import { useDownloads } from '../../stores/downloads'
import { useLayout } from '../../composables/useLayout'
import type { JobFilter } from '../../lib/jobs'

// The same sections as the desktop app's side bar: the downloads by state with their counts, what's managed, settings
defineProps<{ inDrawer?: boolean }>()
const emit = defineEmits<{ navigate: [] }>()
const downloads = useDownloads()
const { collapsed, toggleCollapsed } = useLayout()

const filters: { filter: JobFilter; label: string; icon: Component }[] = [
  { filter: 'all', label: 'All', icon: List },
  { filter: 'active', label: 'Active', icon: Activity },
  { filter: 'completed', label: 'Completed', icon: CircleCheck },
  { filter: 'failed', label: 'Failed', icon: CircleX },
]
const manage: { to: string; label: string; icon: Component }[] = [
  { to: '/locations', label: 'Locations', icon: Folder },
  { to: '/plugins', label: 'Plugins', icon: Puzzle },
  { to: '/accounts', label: 'Accounts', icon: User },
]
</script>

<template>
  <nav class="sidebar" :class="{ 'sidebar--collapsed': collapsed && !inDrawer }" aria-label="Sections">
    <div class="sidebar__groups">
      <p class="sidebar__group">Downloads</p>
      <ul>
        <li v-for="item in filters" :key="item.filter">
          <BaseTooltip :text="`${item.label}: ${downloads.counts[item.filter]}`" side="right" v-if="collapsed && !inDrawer">
            <RouterLink :to="`/downloads/${item.filter}`" class="nav-item" :aria-label="`${item.label}, ${downloads.counts[item.filter]}`">
              <component :is="item.icon" class="nav-item__icon" aria-hidden="true" />
              <span v-if="item.filter === 'failed' && downloads.counts.failed > 0" class="nav-item__marker nav-item__marker--danger" aria-hidden="true" />
              <span v-else-if="item.filter === 'active' && downloads.activity.transferring" class="nav-item__marker nav-item__marker--pulse" aria-hidden="true" />
            </RouterLink>
          </BaseTooltip>
          <RouterLink v-else :to="`/downloads/${item.filter}`" class="nav-item" @click="emit('navigate')">
            <component :is="item.icon" class="nav-item__icon" aria-hidden="true" />
            <span class="nav-item__label">{{ item.label }}</span>
            <span v-if="item.filter === 'active' && downloads.activity.transferring" class="nav-item__pulse" aria-hidden="true" />
            <span
              class="nav-item__count tabular"
              :class="{ 'nav-item__count--danger': item.filter === 'failed' && downloads.counts.failed > 0 }"
              >{{ downloads.counts[item.filter] }}</span
            >
          </RouterLink>
        </li>
      </ul>
      <p class="sidebar__group">Manage</p>
      <ul>
        <li v-for="item in manage" :key="item.to">
          <BaseTooltip v-if="collapsed && !inDrawer" :text="item.label" side="right">
            <RouterLink :to="item.to" class="nav-item" :aria-label="item.label">
              <component :is="item.icon" class="nav-item__icon" aria-hidden="true" />
            </RouterLink>
          </BaseTooltip>
          <RouterLink v-else :to="item.to" class="nav-item" @click="emit('navigate')">
            <component :is="item.icon" class="nav-item__icon" aria-hidden="true" />
            <span class="nav-item__label">{{ item.label }}</span>
          </RouterLink>
        </li>
      </ul>
    </div>
    <div class="sidebar__foot">
      <BaseTooltip v-if="collapsed && !inDrawer" text="Settings" side="right">
        <RouterLink to="/settings" class="nav-item" aria-label="Settings"><Settings class="nav-item__icon" aria-hidden="true" /></RouterLink>
      </BaseTooltip>
      <RouterLink v-else to="/settings" class="nav-item" @click="emit('navigate')">
        <Settings class="nav-item__icon" aria-hidden="true" /><span class="nav-item__label">Settings</span>
      </RouterLink>
      <button v-if="!inDrawer" type="button" class="nav-item" :aria-label="collapsed ? 'Expand the side bar' : 'Collapse the side bar'" @click="toggleCollapsed()">
        <ChevronsRight v-if="collapsed" class="nav-item__icon" aria-hidden="true" />
        <ChevronsLeft v-else class="nav-item__icon" aria-hidden="true" />
        <span v-if="!collapsed" class="nav-item__label">Collapse</span>
      </button>
    </div>
  </nav>
</template>

<style scoped>
.sidebar {
  display: flex;
  flex-direction: column;
  justify-content: space-between;
  width: var(--sidebar-width);
  height: 100%;
  padding: var(--space-4) var(--space-3);
  overflow-y: auto;
  transition: width var(--duration-slow) var(--ease-out);
}
.sidebar--collapsed {
  width: var(--sidebar-collapsed-width);
}
ul {
  margin: 0 0 var(--space-4);
  padding: 0;
  list-style: none;
}
.sidebar__group {
  margin-bottom: var(--space-1);
  padding: 0 var(--space-3);
  color: var(--color-text-subtle);
  font-size: var(--text-xs);
  font-weight: var(--weight-semibold);
  letter-spacing: 0.04em;
  text-transform: uppercase;
}
.sidebar--collapsed .sidebar__group {
  visibility: hidden;
  height: var(--space-2);
}
.sidebar__foot {
  display: flex;
  flex-direction: column;
  gap: 2px;
  padding-top: var(--space-3);
  border-top: 1px solid var(--color-border);
}
.nav-item {
  position: relative;
  display: flex;
  align-items: center;
  gap: var(--space-3);
  width: 100%;
  height: 36px;
  margin-bottom: 2px;
  padding: 0 var(--space-3);
  border: 0;
  border-radius: var(--radius-md);
  background: transparent;
  color: var(--color-text-muted);
  text-align: left;
  cursor: pointer;
  transition: background-color var(--duration-fast) var(--ease-out);
}
.nav-item:hover {
  background: var(--color-bg-muted);
  color: var(--color-text);
}
.nav-item.router-link-active {
  background: var(--color-accent-soft);
  color: var(--color-accent-strong);
  font-weight: var(--weight-semibold);
}
.nav-item__icon {
  width: 18px;
  height: 18px;
  flex: none;
}
.nav-item__label {
  flex: 1;
  white-space: nowrap;
}
.nav-item__count {
  color: var(--color-text-subtle);
  font-size: var(--text-xs);
  font-weight: var(--weight-medium);
}
.nav-item__count--danger {
  min-width: 20px;
  padding: 0 6px;
  border-radius: var(--radius-full);
  background: var(--color-danger-soft);
  color: var(--color-danger);
  text-align: center;
}
.nav-item__pulse,
.nav-item__marker {
  width: 6px;
  height: 6px;
  border-radius: var(--radius-full);
  background: var(--color-accent);
}
.nav-item__pulse,
.nav-item__marker--pulse {
  animation: pulse 1.6s ease-in-out infinite;
}
.nav-item__marker {
  position: absolute;
  top: 8px;
  right: 10px;
}
.nav-item__marker--danger {
  background: var(--color-danger);
}
@keyframes pulse {
  50% {
    opacity: 0.25;
  }
}
</style>
