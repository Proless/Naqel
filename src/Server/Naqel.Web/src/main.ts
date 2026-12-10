import '@fontsource-variable/reem-kufi'
import '@fontsource-variable/readex-pro'
import '@fontsource-variable/martian-mono/standard.css'
import './styles/main.css'
import { _api as iconify } from '@iconify/vue'
import ui from '@nuxt/ui/vue-plugin'
import { createPinia } from 'pinia'
import { createApp } from 'vue'
import App from './App.vue'
import { createNaqelRouter } from './router'
import { useDesktop } from './stores/desktop'
import { useServer } from './stores/server'

// Every icon is bundled; Iconify must never fetch one from its servers, as Naqel sends nothing anywhere unasked
iconify.setFetch(() => Promise.reject(new Error('Icons are bundled with the UI')))

const app = createApp(App)
const pinia = createPinia()
const router = createNaqelRouter()
app.use(pinia).use(router).use(ui)

// Who may use the server decides where the UI starts: signing in, or the transfers
const server = useServer(pinia)
const started = server.start(router)
// In the desktop app's window, the page connects to the app too; it needn't wait for that
void started.then(() => (server.access?.desktop ? useDesktop(pinia).start() : undefined)).catch(() => undefined)
router.beforeEach(async (to) => {
  await started.catch(() => undefined)
  const allowed = server.access?.allowed ?? false
  if (!allowed && to.name !== 'sign-in') {
    return { name: 'sign-in', query: to.fullPath === '/' ? {} : { next: to.fullPath } }
  }
  if (allowed && to.name === 'sign-in') {
    return typeof to.query.next === 'string' ? to.query.next : '/'
  }
  return true
})

app.mount('#app')
