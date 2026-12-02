import { createRouter, createWebHistory, type RouteRecordRaw } from 'vue-router'
import DownloadsView from './views/DownloadsView.vue'
import SignInView from './views/SignInView.vue'
import ComingView from './views/ComingView.vue'
import LocationsView from './views/LocationsView.vue'
import PluginsView from './views/PluginsView.vue'
import AccountsView from './views/AccountsView.vue'
import { jobFilters } from './lib/jobs'

const filterTitles: Record<string, string> = { all: 'All downloads', active: 'Active', completed: 'Completed', failed: 'Failed' }

export const routes: RouteRecordRaw[] = [
  { path: '/', redirect: '/downloads/all' },
  { path: '/sign-in', name: 'sign-in', component: SignInView, meta: { bare: true, title: 'Sign in' } },
  {
    path: `/downloads/:filter(${jobFilters.join('|')})`,
    name: 'downloads',
    component: DownloadsView,
    meta: { title: 'Downloads' },
    beforeEnter: (to) => {
      to.meta.title = filterTitles[String(to.params.filter)]
    },
  },
  { path: '/locations', name: 'locations', component: LocationsView, meta: { title: 'Locations' } },
  { path: '/plugins', name: 'plugins', component: PluginsView, meta: { title: 'Plugins' } },
  { path: '/accounts', name: 'accounts', component: AccountsView, meta: { title: 'Accounts' } },
  { path: '/settings', name: 'settings', component: ComingView, props: { title: 'Settings' }, meta: { title: 'Settings' } },
  { path: '/:rest(.*)*', redirect: '/downloads/all' },
]

export function createNaqelRouter() {
  return createRouter({ history: createWebHistory(), routes })
}
