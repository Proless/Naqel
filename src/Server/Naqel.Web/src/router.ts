import { createRouter, createWebHistory, type RouteRecordRaw } from 'vue-router'
import TransfersView from './views/TransfersView.vue'
import SignInView from './views/SignInView.vue'
import LocationsView from './views/LocationsView.vue'
import PluginsView from './views/PluginsView.vue'
import AccountsView from './views/AccountsView.vue'
import SettingsView from './views/SettingsView.vue'

export const routes: RouteRecordRaw[] = [
  { path: '/', redirect: '/transfers' },
  { path: '/sign-in', name: 'sign-in', component: SignInView, meta: { bare: true, title: 'Sign in' } },
  // What's shown is in the query: ?state=, ?direction=, ?location=, and links to add as ?add=
  { path: '/transfers', name: 'transfers', component: TransfersView, meta: { title: 'Transfers' } },
  { path: '/locations', name: 'locations', component: LocationsView, meta: { title: 'Locations' } },
  { path: '/plugins', name: 'plugins', component: PluginsView, meta: { title: 'Plugins' } },
  { path: '/accounts', name: 'accounts', component: AccountsView, meta: { title: 'Accounts' } },
  { path: '/settings', name: 'settings', component: SettingsView, meta: { title: 'Settings' } },
  { path: '/:rest(.*)*', redirect: '/transfers' },
]

export function createNaqelRouter() {
  return createRouter({ history: createWebHistory(), routes })
}
