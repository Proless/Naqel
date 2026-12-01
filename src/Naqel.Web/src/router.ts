import { createRouter, createWebHistory, type RouteRecordRaw } from 'vue-router'
import DownloadsView from './views/DownloadsView.vue'
import SignInView from './views/SignInView.vue'
import ComingView from './views/ComingView.vue'
import { jobFilters } from './state/jobs'

export const routes: RouteRecordRaw[] = [
  { path: '/', redirect: '/downloads/all' },
  { path: '/sign-in', name: 'sign-in', component: SignInView, meta: { bare: true } },
  {
    path: `/downloads/:filter(${jobFilters.join('|')})`,
    name: 'downloads',
    component: DownloadsView,
  },
  { path: '/locations', name: 'locations', component: ComingView, props: { title: 'Locations' } },
  { path: '/plugins', name: 'plugins', component: ComingView, props: { title: 'Plugins' } },
  { path: '/accounts', name: 'accounts', component: ComingView, props: { title: 'Accounts' } },
  { path: '/settings', name: 'settings', component: ComingView, props: { title: 'Settings' } },
  { path: '/:rest(.*)*', redirect: '/downloads/all' },
]

export function createNaqelRouter() {
  return createRouter({ history: createWebHistory(), routes })
}
