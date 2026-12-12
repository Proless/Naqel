/// <reference types="vite/client" />

import 'vue-router'

declare module 'vue-router' {
  interface RouteMeta {
    /** The section's name, for the page's title and its heading: a key in the catalogs */
    title?: string
    /** The side bar's group it's in, as the overline above its heading: a key in the catalogs */
    group?: 'nav.main' | 'nav.management' | 'nav.naqel'
    /** Shown without the side bar, such as signing in */
    bare?: boolean
  }
}
