import { createRouter, createWebHistory, type RouteRecordRaw } from 'vue-router'
import AboutView from './views/AboutView.vue'
import TransfersView from './views/TransfersView.vue'
import SignInView from './views/SignInView.vue'
import LocationsView from './views/LocationsView.vue'
import LocationFilesView from './views/LocationFilesView.vue'
import ChoosePluginsView from './views/ChoosePluginsView.vue'
import PluginPageView from './views/PluginPageView.vue'
import SettingsView from './views/SettingsView.vue'
import AccessView from './views/settings/AccessView.vue'
import AccountsView from './views/settings/AccountsView.vue'
import AppearanceView from './views/settings/AppearanceView.vue'
import DesktopView from './views/settings/DesktopView.vue'
import LanguageView from './views/settings/LanguageView.vue'
import PluginSettingsView from './views/settings/PluginSettingsView.vue'
import PluginSourcesView from './views/settings/PluginSourcesView.vue'
import PluginsView from './views/settings/PluginsView.vue'
import TransferSettingsView from './views/settings/TransferSettingsView.vue'
import { useDesktop } from './stores/desktop'
import { useServer } from './stores/server'

declare module 'vue-router' {
  interface RouteMeta {
    /** The page's title, as a key of the catalog */
    title?: string
    /** Shown without the frame, as before signing in */
    bare?: boolean
    /** The page this one belongs to, which its header leads back to: on a phone, or, where no menu has it, always */
    parent?: { to: string; title: string; always?: boolean; /** Only on a phone, as the side bar has it itself */ narrow?: boolean }
  }
}

const settings = { to: '/settings', title: 'nav.settings' }
const plugins = { to: '/settings/plugins', title: 'nav.plugins', always: true }

// The transfers, the plugins' pages, the locations, and in the settings, a page each, what Naqel is told once
export const routes: RouteRecordRaw[] = [
  { path: '/', redirect: '/transfers' },
  { path: '/sign-in', name: 'sign-in', component: SignInView, meta: { bare: true, title: 'nav.signIn' } },
  // The plugins to choose from, once, as Naqel comes without any; it leads on to ?next=
  { path: '/choose-plugins', name: 'choose-plugins', component: ChoosePluginsView, meta: { bare: true, title: 'plugins.choose.title' } },
  // Every transfer; what's shown is in the query: ?group=, ?type=, ?location=, and links to add as ?add=
  { path: '/transfers', name: 'transfers', component: TransfersView, meta: { title: 'nav.transfers' } },
  // A plugin's page, such as Real-Debrid's of the account, titled as the plugin calls it
  { path: '/pages/:plugin/:page', name: 'plugin-page', component: PluginPageView },
  { path: '/locations', name: 'locations', component: LocationsView, meta: { title: 'nav.locations' } },
  // What's in a location, its folder as ?path=, or its trash
  { path: '/locations/:name/:trash(trash)?', name: 'location-files', component: LocationFilesView, meta: { title: 'nav.locations', parent: { to: '/locations', title: 'nav.locations' } } },
  // The settings' menu, beside each of their pages, or on a phone a page of its own, /settings
  {
    path: '/settings',
    name: 'settings',
    component: SettingsView,
    meta: { title: 'nav.settings' },
    children: [
      { path: 'transfers', component: TransferSettingsView, meta: { title: 'nav.transfers', parent: settings } },
      { path: 'plugins', component: PluginsView, meta: { title: 'nav.plugins', parent: settings } },
      { path: 'plugins/:plugin', name: 'plugin-settings', component: PluginSettingsView, meta: { title: 'nav.plugins', parent: plugins } },
      { path: 'plugin-sources', component: PluginSourcesView, meta: { title: 'settings.pluginSources.title', parent: plugins } },
      { path: 'accounts', component: AccountsView, meta: { title: 'nav.accounts', parent: settings } },
      // The desktop app's own API, for its window only, has no password or keys
      { path: 'access', component: AccessView, meta: { title: 'nav.access', parent: settings }, beforeEnter: () => (useServer().access?.desktop ? '/settings' : true) },
      { path: 'appearance', component: AppearanceView, meta: { title: 'settings.appearance.title', parent: settings } },
      { path: 'language', component: LanguageView, meta: { title: 'settings.language.title', parent: settings } },
      // On a server's page in the app's window, the app opens them itself, and the page stays where it is
      { path: 'desktop', component: DesktopView, meta: { title: 'settings.desktop.title', parent: settings }, beforeEnter: () => !useDesktop().settingsInApp || (void useDesktop().showSettings().catch(() => undefined), false) },
      { path: ':rest(.*)+', redirect: '/settings' },
    ],
  },
  { path: '/about', name: 'about', component: AboutView, meta: { title: 'nav.about', parent: { ...settings, narrow: true } } },
  { path: '/:rest(.*)*', redirect: '/transfers' },
]

export function createNaqelRouter() {
  return createRouter({
    history: createWebHistory(),
    routes,
    // A page opens at its top, and going back returns to where it was; a filter in the address changes nothing
    scrollBehavior: (to, from, saved) => saved ?? (to.path === from.path ? undefined : { top: 0 }),
  })
}
