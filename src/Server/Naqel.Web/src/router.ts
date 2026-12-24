import { createRouter, createWebHistory, type RouteRecordRaw } from 'vue-router'
import TransfersView from './views/TransfersView.vue'
import SignInView from './views/SignInView.vue'
import LocationsView from './views/LocationsView.vue'
import LocationFilesView from './views/LocationFilesView.vue'
import PluginsView from './views/PluginsView.vue'
import AccountsView from './views/AccountsView.vue'
import AccessView from './views/AccessView.vue'
import SettingsView from './views/SettingsView.vue'
import AboutView from './views/AboutView.vue'
import PluginPageView from './views/PluginPageView.vue'
import { useServer } from './stores/server'

// The side bar's sections: the transfers and the plugins' pages; managing the locations, plugins, accounts and, on a
// server, who may use it; and at its foot the settings and what Naqel is
export const routes: RouteRecordRaw[] = [
  { path: '/', redirect: '/transfers' },
  { path: '/sign-in', name: 'sign-in', component: SignInView, meta: { bare: true, title: 'nav.signIn' } },
  // Every transfer; what's shown is in the query: ?state=, ?direction=, ?location=, and links to add as ?add=
  { path: '/transfers', name: 'transfers', component: TransfersView, meta: { title: 'nav.transfers', group: 'nav.main' } },
  // A plugin's page, such as yt-dlp's search, titled as the plugin calls it
  { path: '/pages/:pluginId/:page', name: 'plugin-page', component: PluginPageView, meta: { group: 'nav.main' } },
  { path: '/locations', name: 'locations', component: LocationsView, meta: { title: 'nav.locations', group: 'nav.management' } },
  // What's in a location, its folder as ?path=, or its trash, ?trash
  { path: '/locations/:name', name: 'location-files', component: LocationFilesView, meta: { title: 'nav.locations', group: 'nav.management' } },
  { path: '/plugins', name: 'plugins', component: PluginsView, meta: { title: 'nav.plugins', group: 'nav.management' } },
  { path: '/accounts', name: 'accounts', component: AccountsView, meta: { title: 'nav.accounts', group: 'nav.management' } },
  // The desktop app's own API, for its window only, has no password or keys
  {
    path: '/access',
    name: 'access',
    component: AccessView,
    meta: { title: 'nav.access', group: 'nav.management' },
    beforeEnter: () => (useServer().access?.desktop ? { name: 'transfers' } : true),
  },
  // A page for each part of the settings: /settings/transfers, /settings/appearance, and each plugin's,
  // /settings/plugins/<id>; the view sends /settings to the first
  { path: '/settings/:section?/:item?', name: 'settings', component: SettingsView, meta: { title: 'nav.settings', group: 'nav.naqel' } },
  { path: '/about', name: 'about', component: AboutView, meta: { title: 'nav.about', group: 'nav.naqel' } },
  { path: '/:rest(.*)*', redirect: '/transfers' },
]

export function createNaqelRouter() {
  return createRouter({ history: createWebHistory(), routes })
}
