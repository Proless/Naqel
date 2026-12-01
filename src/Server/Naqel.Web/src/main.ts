import '@fontsource-variable/inter'
import './styles/tokens.css'
import './styles/base.css'
import { createPinia } from 'pinia'
import { createApp } from 'vue'
import App from './App.vue'
import { createNaqelRouter } from './router'
import { useServer } from './stores/server'

const app = createApp(App)
const pinia = createPinia()
const router = createNaqelRouter()
app.use(pinia).use(router)

// Who may use the server decides where the UI starts: signing in, or the downloads
const server = useServer(pinia)
const started = server.start(router)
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
