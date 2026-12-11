/// <reference types="vite/client" />

import 'vue-router'

declare module 'vue-router' {
  interface RouteMeta {
    /** The section's name, for the page's title and its heading */
    title?: string
    /** The side bar's group it's in, as the overline above its heading */
    group?: 'Main' | 'Management' | 'Naqel'
    /** Shown without the side bar, such as signing in */
    bare?: boolean
  }
}
