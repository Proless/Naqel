import { createApp } from 'vue'
import App from './App.vue'
import { createNaqelRouter } from './router'
import { createNaqel, naqelKey } from './state/naqel'

const router = createNaqelRouter()
const naqel = createNaqel(router)

// Who may use the server decides where the UI starts: signing in, or the downloads
const started = naqel.start()
router.beforeEach(async (to) => {
  await started.catch(() => undefined)
  const allowed = naqel.access.value?.allowed ?? false
  if (!allowed && to.name !== 'sign-in') {
    return { name: 'sign-in', query: to.fullPath === '/' ? {} : { next: to.fullPath } }
  }
  if (allowed && to.name === 'sign-in') {
    return typeof to.query.next === 'string' ? to.query.next : '/'
  }
  return true
})

createApp(App).use(router).provide(naqelKey, naqel).mount('#app')
